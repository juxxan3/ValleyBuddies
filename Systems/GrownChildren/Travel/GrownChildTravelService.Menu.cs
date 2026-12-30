using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.5.0 The game's own chest window, with as many slots as the backpack really has and one line above it: how much is used.
/// </summary>
internal sealed class TravelBackpackMenu : ItemGrabMenu
{
    private const int SlotIdOffset = 53910;
    private readonly string _status;
    private readonly int _slots;
    /// <summary>The chest window's own draw(SpriteBatch), bound once (a method group only matches the exact parameter list).</summary>
    private readonly Action<SpriteBatch> _drawChest;

    public TravelBackpackMenu(IList<Item> goods, InventoryMenu.highlightThisItem highlight, behaviorOnItemSelect onPut, behaviorOnItemSelect onTake, string status, int slots, object context)
        : base(goods, reverseGrab: false, showReceivingMenu: true, highlightFunction: highlight, behaviorOnItemSelectFunction: onPut, message: null,
            behaviorOnItemGrab: onTake, snapToBottom: false, canBeExitedWithKey: true, playRightClickSound: true, allowRightClick: true,
            showOrganizeButton: false, source: source_chest, sourceItem: null, whichSpecialButton: -1, context: context)
    {
        _status = status;
        _slots = slots;
        _drawChest = base.draw;
        TryUseOneRow(goods, highlight);
    }

    /// <summary>The game rebuilds its 36 slots when the window changes size: put the short row back.</summary>
    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        if (ItemsToGrabMenu != null)
            TryUseOneRow(ItemsToGrabMenu.actualInventory, ItemsToGrabMenu.highlightMethod);
    }

    private void TryUseOneRow(IList<Item> goods, InventoryMenu.highlightThisItem highlight)
    {
        try
        {
            UseOneRow(goods, highlight, _slots);
        }
        catch (Exception ex)
        {
            // The window still works with the game's own 36 slots: only the first ones can be filled
            ModEntry.ModMonitor?.LogOnce($"[GrownChildren][Travel] Backpack window kept the default layout: {ex.Message}", LogLevel.Trace);
        }
    }

    /// <summary>One row with exactly the slots the backpack has, centred over the player's inventory, wired like the game wires its own chests.</summary>
    private void UseOneRow(IList<Item> goods, InventoryMenu.highlightThisItem highlight, int slots)
    {
        ItemsToGrabMenu = new InventoryMenu(Game1.uiViewport.Width / 2 - slots * 64 / 2, yPositionOnScreen + 64, playerInventory: false, goods, highlight, slots, 1);
        ItemsToGrabMenu.populateClickableComponentList();
        foreach (ClickableComponent slot in ItemsToGrabMenu.inventory)
        {
            if (slot == null)
                continue;
            slot.myID += SlotIdOffset;
            slot.upNeighborID += SlotIdOffset;
            slot.rightNeighborID += SlotIdOffset;
            slot.downNeighborID = -7777;
            slot.leftNeighborID += SlotIdOffset;
            slot.fullyImmutable = true;
        }
        if (Game1.options.SnappyMenus)
        {
            populateClickableComponentList();
            snapToDefaultClickableComponent();
        }
    }

    /// <summary>
    /// The chest window first, then the line above it. The chest's own draw goes through <see cref="_drawChest"/>: a plain
    /// base.draw(b) here picks the inventory window's draw(b, upper, description...) overload, and the slots are never drawn.
    /// </summary>
    public override void draw(SpriteBatch b)
    {
        _drawChest(b);
        if (ItemsToGrabMenu == null || string.IsNullOrEmpty(_status))
            return;
        Vector2 size = Game1.smallFont.MeasureString(_status);
        int boxWidth = (int)size.X + 48;
        int boxHeight = (int)size.Y + 32;
        int x = Math.Max(8, ItemsToGrabMenu.xPositionOnScreen + ItemsToGrabMenu.width / 2 - boxWidth / 2);
        int y = Math.Max(8, ItemsToGrabMenu.yPositionOnScreen - 60 - boxHeight);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), x, y, boxWidth, boxHeight, Color.White, 1f, drawShadow: true);
        Utility.drawTextWithShadow(b, _status, Game1.smallFont, new Vector2(x + 24, y + 18), Game1.textColor);
        drawMouse(b);
    }
}

/// <summary>
/// v9.5.0 Travel conversation of the Family Hub: backpack (the game's own chest window), letter, split and connection.
/// Only vanilla windows are used, so mouse, gamepad and Android behave as in the rest of the game.
/// </summary>
public sealed partial class GrownChildTravelService
{
    /// <summary>Backpack being filled. Its contents are already out of the inventory: they always come back if it is abandoned.</summary>
    private Chest? _packing;
    private string _packingChildId = string.Empty;
    /// <summary>v10.0.0 The handwritten lines for the trip being packed (cleaned and checked). Never kept between trips.</summary>
    private string _packingNote = string.Empty;

    public bool CanOpenMenuFor(GrownChildProfile? profile)
    {
        return IsEnabled && profile != null && profile.IsIndependent
            && (profile.OwnerFarmerId == Game1.player.UniqueMultiplayerID || !Game1.IsMultiplayer);
    }

    private static bool IsBusyAtHome(GrownChildProfile profile)
    {
        return profile.CourtshipStage == 3
            || !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            || profile.DinnerScheduledTotalDay >= Today
            || GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile)
            || NpcActionExecutor.Instance.IsManagedCompanion(profile.ChildNpcId);
    }

    public void OpenMenu(string childNpcId)
    {
        if (!TryGetChild(childNpcId, out var profile) || !CanOpenMenuFor(profile))
            return;

        var trip = _state.Trips.FirstOrDefault(t => t.ChildNpcId == childNpcId && Today < t.ReturnTotalDay);
        bool waiting = _state.Trips.Any(t => t.ChildNpcId == childNpcId && Today >= t.ReturnTotalDay);
        int rest = _state.RestUntilTotalDay.TryGetValue(childNpcId, out int until) ? until - Today : 0;
        bool packed = trip != null && Today < trip.DepartTotalDay;
        bool canPrepare = trip == null && !waiting && rest <= 0 && !IsBusyAtHome(profile);

        var tokens = new
        {
            childName = profile.DisplayName,
            trips = _state.TripsCompleted,
            days = trip != null && !packed ? trip.ReturnTotalDay - Today : Math.Max(0, rest)
        };
        string question = I18n.Get("grown_child.travel.menu." + (packed ? "packed" : trip != null ? "away" : waiting ? "waiting"
            : rest > 0 ? "rest" : canPrepare ? "idle" : "busy"), tokens);

        var options = new List<(string, string)>();
        if (IsSad(childNpcId) && trip == null)
            options.Add(("comfort", T("opt.comfort", tokens)));
        if (canPrepare)
            options.Add(("prepare", T("opt.prepare")));
        if (canPrepare && _state.LastGoods.Count > 0)
            options.Add(("again", T("opt.prepare_again")));
        if (packed)
            options.Add(("unpack", T("opt.unpack")));
        if (_state.ReturnedGoods.Count > 0)
            options.Add(("collect", T("opt.collect")));
        if (IsOnline)
            options.Add(("mailbox", T("opt.mailbox")));
        options.Add(("passport", T("opt.passport")));
        options.Add(("connection", T("opt.connection")));
        options.Add(("close", T("opt.close")));

        Ask(childNpcId, question, options, answer =>
        {
            switch (answer)
            {
                case "comfort":
                    Next("comfort", () => Comfort(profile));
                    break;
                case "passport":
                    Next("passport", () => Game1.activeClickableMenu = new TravelPassportMenu(childNpcId, profile.DisplayName, _state.Passport));
                    break;
                case "prepare":
                    Next("pack", () => StartPacking(childNpcId));
                    break;
                case "unpack":
                    if (trip != null && Today < trip.DepartTotalDay && _state.Trips.Remove(trip))
                    {
                        ReturnGoods(trip.Goods);
                        _state.RestUntilTotalDay.Remove(childNpcId);
                        Next("collect", CollectReturnedGoods);
                    }
                    break;
                case "collect":
                    Next("collect", CollectReturnedGoods);
                    break;
                case "again":
                    Next("pack", () => StartPacking(childNpcId, likeLastTime: true));
                    break;
                case "connection":
                    Next("connection", () => OpenConnectionMenu(childNpcId));
                    break;
                case "mailbox":
                    Notify("grown_child.travel.hud.checking");
                    AskForNews(tell: true);
                    TryReceiveGuest();
                    _syncRequested = true;
                    break;
            }
        });
    }

    /// <summary>The switches that are touched once in a while live one step away, so the everyday list stays short.</summary>
    private void OpenConnectionMenu(string childNpcId)
    {
        bool relay = HasRelay;
        var options = new List<(string, string)>
        {
            ("online", T(!relay ? "opt.online_need" : _consent.OnlineEnabled ? "opt.online_on" : "opt.online_off"))
        };
        if (relay && _consent.OnlineEnabled)
        {
            options.Add(("guests", T(_consent.ReceiveGuests ? "opt.guests_on" : "opt.guests_off")));
            options.Add(("notes", T(_consent.ShowNotes ? "opt.notes_on" : "opt.notes_off")));
        }
        if (!string.IsNullOrEmpty(_consent.SecretToken))
            options.Add(("forget", T("opt.forget")));
        options.Add(("back", T("opt.back")));

        Ask(childNpcId, T("connection_question"), options, answer =>
        {
            switch (answer)
            {
                case "online":
                    if (!HasRelay)
                    {
                        Notify("grown_child.travel.hud.need_dreams");
                    }
                    else if (_consent.OnlineEnabled)
                    {
                        _consent.OnlineEnabled = false;
                        SaveConsent();
                        Next("connection", () => OpenConnectionMenu(childNpcId));
                    }
                    else
                    {
                        Next("consent", () => AskConsent(childNpcId));
                    }
                    break;
                case "guests":
                    _consent.ReceiveGuests = !_consent.ReceiveGuests;
                    SaveConsent();
                    Next("connection", () => OpenConnectionMenu(childNpcId));
                    break;
                case "notes":
                    _consent.ShowNotes = !_consent.ShowNotes;
                    SaveConsent();
                    Next("connection", () => OpenConnectionMenu(childNpcId));
                    break;
                case "forget":
                    Forget();
                    break;
                case "back":
                    Next("menu", () => OpenMenu(childNpcId));
                    break;
            }
        });
    }

    private static string T(string key, object? tokens = null) => I18n.Get($"grown_child.travel.{key}", tokens);

    // ── Connection ───────────────────────────────────────────────────────────────────────────────────────────

    private void AskConsent(string childNpcId)
    {
        Ask(childNpcId, T("online_question"), new[] { ("yes", T("opt.yes")), ("no", T("opt.no")) }, answer =>
        {
            if (answer == "yes")
            {
                if (string.IsNullOrEmpty(_consent.SecretToken))
                    _consent.SecretToken = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                _consent.OnlineEnabled = true;
                SaveConsent();
            }
            // Back to the everyday list: with the connection just turned on, the mailbox is right there
            Next("menu", () => OpenMenu(childNpcId));
        });
    }

    private void SaveConsent() => _helper?.Data.WriteGlobalData(ConsentKey, _consent);

    /// <summary>Deletes this farm's data from the server. The goods that were waiting there come back by letter.</summary>
    private void Forget()
    {
        Post("forget", new { }, answer =>
        {
            if (answer == null)
            {
                Notify("grown_child.travel.hud.offline");
                return;
            }
            _consent.OnlineEnabled = false;
            SaveConsent();
            _state.PendingAcks.Clear();
            _state.PendingCancels.Clear();
            _state.PendingReports.Clear();
            foreach (var trip in _state.Trips.Where(t => t.Online).ToList())
            {
                trip.Uploaded = false;
                if (Today < trip.ReturnTotalDay)
                    trip.Online = false;
                else if (TryGetChild(trip.ChildNpcId, out var profile))
                    Settle(trip, profile, Array.Empty<int>(), string.Empty, string.Empty, 0);
            }
            Notify("grown_child.travel.hud.forgotten");
        });
    }

    // ── Backpack ─────────────────────────────────────────────────────────────────────────────────────────────

    private void StartPacking(string childNpcId, bool likeLastTime = false)
    {
        AbandonPacking();
        _packing = new Chest(playerChest: true);
        _packingChildId = childNpcId;
        _packingNote = string.Empty;
        if (likeLastTime)
            RefillLikeLastTime(Game1.player);
        ShowBackpack();
    }

    /// <summary>Puts in what went last time, as far as the player still has it. The window opens afterwards to add or take out.</summary>
    private void RefillLikeLastTime(Farmer who)
    {
        if (_packing == null)
            return;
        foreach (var good in _state.LastGoods)
        {
            int wanted = good.Count;
            foreach (Item item in who.Items.ToList())
            {
                if (wanted <= 0)
                    break;
                if (item == null || item.ItemId != good.Id || item.Quality != good.Quality || IsCraftPiece(item) || !IsGoodForTrip(item))
                    continue;
                int take = Math.Min(Math.Min(item.Stack, wanted), RoomInBackpack(item, out Item? sameKind));
                if (take <= 0)
                    continue;
                AddToBackpack(item, sameKind, take);
                wanted -= take;
                if (take >= item.Stack)
                    who.removeItemFromInventory(item);
                else
                    item.Stack -= take;
            }
        }
    }

    /// <summary>How many of this item still fit: value limit, stack size, number of kinds and size of the message to the server.</summary>
    private int RoomInBackpack(Item item, out Item? sameKind)
    {
        sameKind = null;
        if (_packing == null)
            return 0;
        var asGood = ToGood(item);
        int unit = GetUnitPrice(asGood);
        // The value limit is for ordinary goods. A hand-made piece is worth far more than the whole limit, so it does not
        // count toward it: what bounds the pieces is the number of kinds and the size of their designs (checked below).
        int room = unit <= 0 ? 0
            : IsCraft(asGood) ? 1
            : Math.Max(0, MaxBackpackValue - PlainValue(_packing.Items.Where(i => i != null).Select(ToGood))) / unit;
        sameKind = _packing.Items.FirstOrDefault(i => i != null && i.canStackWith(item));
        if (sameKind != null)
            room = Math.Min(room, sameKind.maximumStackSize() - sameKind.Stack);
        else if (_packing.Items.Count >= MaxKinds)
            room = 0;
        // Hand-made pieces carry their design with them: only so many fit in one letter to the server
        if (IsCraft(asGood) && _packing.Items.Where(i => i != null).Select(ToGood).Sum(g => g.Code.Length) + asGood.Code.Length > MaxCraftCodeChars)
            room = 0;
        // The whole backpack travels in one short message (4 KB with names and looks): a new kind must still fit
        if (sameKind == null && _packing.Items.Where(i => i != null).Select(ToGood).Sum(WireCost) + WireCost(asGood) > MaxGoodsWireBytes)
            room = 0;
        return room;
    }

    private void AddToBackpack(Item item, Item? sameKind, int take)
    {
        if (sameKind != null)
        {
            sameKind.Stack += take;
            return;
        }
        var part = item.getOne();
        part.Stack = take;
        _packing!.Items.Add(part);
    }

    private void ShowBackpack(Item? held = null)
    {
        if (_packing == null)
            return;
        int snapped = Game1.activeClickableMenu?.currentlySnappedComponent?.myID ?? -1;
        string status = T("pack_status", new
        {
            used = _packing.Items.Count,
            slots = MaxKinds,
            value = PlainValue(_packing.Items.Select(ToGood)).ToString("N0"),
            max = MaxBackpackValue.ToString("N0")
        });
        var menu = new TravelBackpackMenu(_packing.Items, IsGoodForTrip, PutInBackpack, TakeFromBackpack, status, MaxKinds, context: this)
        {
            heldItem = held,
            exitFunction = FinishPacking
        };
        Game1.activeClickableMenu = menu;
        if (snapped != -1 && Game1.options.SnappyMenus)
        {
            menu.currentlySnappedComponent = menu.getComponentWithID(snapped);
            menu.snapCursorToCurrentSnappedComponent();
        }
    }

    private static TravelGood ToGood(Item item)
        => IsCraftPiece(item) ? CraftToGood(item)
            : Crafts.CraftCooking.IsDish(item) ? new() { Id = Crafts.CraftCooking.ToWireId(item), Count = item.Stack, Quality = item.Quality == StardewValley.Object.bestQuality ? StardewValley.Object.bestQuality : 0 }
            : new() { Id = item.ItemId, Count = item.Stack, Quality = item.Quality };

    private void PutInBackpack(Item item, Farmer who)
    {
        if (_packing == null || item == null)
            return;
        item.Stack = Math.Max(1, item.Stack);

        int take = Math.Min(item.Stack, RoomInBackpack(item, out Item? sameKind));
        if (take > 0)
            AddToBackpack(item, sameKind, take);

        Item? rest = null;
        if (take < item.Stack)
        {
            item.Stack -= take;
            rest = who.addItemToInventory(item);
            Game1.addHUDMessage(new HudNotice(T("too_much"), HUDMessage.error_type));
        }
        else
        {
            who.removeItemFromInventory(item);
        }
        ShowBackpack(rest);
    }

    private void TakeFromBackpack(Item item, Farmer who)
    {
        if (_packing == null || !who.couldInventoryAcceptThisItem(item))
            return;
        _packing.Items.Remove(item);
        _packing.clearNulls();
        ShowBackpack();
    }

    private void FinishPacking()
    {
        if (_packing == null)
            return;
        _packing.clearNulls();
        if (_packing.Items.Count == 0)
        {
            _packing = null;
            Notify("grown_child.travel.empty");
            return;
        }
        Next("letter", AskLetter);
    }

    private void AskLetter()
    {
        if (_packing == null || !TryGetChild(_packingChildId, out var profile))
        {
            AbandonPacking();
            return;
        }
        var options = new List<(string, string)>();
        int lastLetter = _state.LastLetter;
        bool lastAllToChild = _state.LastAllToChild;
        if (lastLetter >= 1 && lastLetter <= LetterCount)
        {
            options.Add(("same", T("opt.same_as_last", new
            {
                letter = T($"letter.{lastLetter}.label"),
                split = lastAllToChild ? T("split.child", new { childName = profile.DisplayName }) : T("split.half")
            })));
        }
        for (int i = 1; i <= LetterCount; i++)
            options.Add(($"letter_{i}", T($"letter.{i}.label")));
        // Handwritten lines only travel to a real farm: a made-up farm has nobody to read them
        if (IsOnline)
            options.Add(("note", T(_packingNote.Length == 0 ? "opt.note_add" : "opt.note_change")));
        options.Add(("cancel", T("opt.unpack")));
        string question = T("letter_question", new { childName = profile.DisplayName });
        if (_packingNote.Length > 0)
            question += " " + T("note.ready");
        Ask(_packingChildId, question, options, answer =>
        {
            if (answer == "note")
                Next("note", () => WriteNote(profile.DisplayName));
            else if (answer == "same")
                Next("depart", () => Pack(profile, lastLetter, lastAllToChild));
            else if (answer.StartsWith("letter_", StringComparison.Ordinal) && int.TryParse(answer.AsSpan(7), out int letter))
                Next("split", () => AskSplit(letter));
            else
                Next("collect", CancelPacking);
        });
    }

    /// <summary>The sheet of paper. Whatever happens there, the farmer comes back to the choice of letter.</summary>
    private void WriteNote(string childName)
    {
        if (_packing == null)
            return;
        Game1.activeClickableMenu = new TravelNoteMenu(_packingNote, childName, note =>
        {
            if (note != null)
                _packingNote = note;
            Next("letter", AskLetter);
        });
    }

    private void AskSplit(int letter)
    {
        if (_packing == null || !TryGetChild(_packingChildId, out var profile))
        {
            AbandonPacking();
            return;
        }
        string value = GetValue(_packing.Items.Select(ToGood)).ToString("N0");
        var options = new[]
        {
            ("half", T("split.half")),
            ("child", T("split.child", new { childName = profile.DisplayName })),
            ("cancel", T("opt.unpack"))
        };
        Ask(_packingChildId, T("split_question", new { value }), options, answer =>
        {
            if (answer is "half" or "child")
                Next("depart", () => Pack(profile, letter, allToChild: answer == "child"));
            else
                Next("collect", CancelPacking);
        });
    }

    private void Pack(GrownChildProfile profile, int letter, bool allToChild)
    {
        if (_packing == null)
            return;
        var trip = new TravelTrip
        {
            TripId = Guid.NewGuid().ToString("N"),
            ChildNpcId = profile.ChildNpcId,
            DepartTotalDay = Today + 1,
            ReturnTotalDay = Today + 1 + DaysAway,
            Goods = _packing.Items.Select(ToGood).ToList(),
            Letter = letter,
            Note = IsOnline && TravelNoteFilter.IsAcceptable(_packingNote) ? _packingNote : string.Empty,
            AllToChild = allToChild,
            Online = IsOnline
        };
        _packing = null;
        _packingNote = string.Empty;
        _state.Trips.Add(trip);
        // Remembered so the next trip takes two clicks (hand-made pieces are one of a kind: they are not repeated)
        _state.LastLetter = letter;
        _state.LastAllToChild = allToChild;
        _state.LastGoods = trip.Goods.Where(g => !IsCraft(g)).Select(g => new TravelGood { Id = g.Id, Count = g.Count, Quality = g.Quality }).ToList();
        // Sending a child to a real farm is the player's request to talk to the server (after tonight's save)
        _syncRequested |= trip.Online;
        _state.RestUntilTotalDay[profile.ChildNpcId] = trip.ReturnTotalDay + RestDaysBetweenTrips;

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string line = T("packed_line", new { parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, Game1.player) });
        if (npc == null)
            return;
        PostDialogueInviteMonitor.SuppressCurrentInteraction(npc.Name);
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.DrawDialogue(new Dialogue(npc, null, line));
    }

    private void CancelPacking()
    {
        AbandonPacking();
        CollectReturnedGoods();
    }

    /// <summary>Nothing is lost if the player walks away, falls asleep or turns the module off in the middle.</summary>
    private void AbandonPacking()
    {
        if (_packing == null)
            return;
        ReturnGoods(_packing.Items.Where(i => i != null).Select(ToGood));
        _packing = null;
        _packingNote = string.Empty;
    }

    private void CollectReturnedGoods()
    {
        if (_state.ReturnedGoods.Count == 0)
            return;
        var items = new List<Item>();
        foreach (var good in _state.ReturnedGoods)
        {
            for (int left = good.Count; left > 0;)
            {
                var item = CreateItem(good, 1, Game1.player.Name);
                if (item == null)
                    break;
                item.Stack = Math.Min(left, item.maximumStackSize());
                left -= item.Stack;
                items.Add(item);
            }
        }
        _state.ReturnedGoods.Clear();
        foreach (var item in items.ToList())
        {
            if (Game1.player.addItemToInventoryBool(item))
                items.Remove(item);
        }
        Game1.playSound("pickUpItem");
        // No room: what is left stays in the backpack for another time
        if (items.Count > 0)
        {
            ReturnGoods(items.Select(ToGood));
            Game1.addHUDMessage(new HudNotice(T("no_room"), HUDMessage.error_type));
        }
    }

    // ── QA ───────────────────────────────────────────────────────────────────────────────────────────────────

    public string RunQaCommand(string[] args)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return "Load a save as the main player first.";
        string action = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        switch (action)
        {
            case "menu":
                var profile = GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault(p => p.IsIndependent
                    && (args.Length < 2 || string.Equals(p.ChildNpcId, args[1], StringComparison.OrdinalIgnoreCase)
                        || string.Equals(p.DisplayName, args[1], StringComparison.OrdinalIgnoreCase)));
                if (profile == null)
                    return "No independent child found.";
                OpenMenu(profile.ChildNpcId);
                return $"Travel menu opened for '{profile.DisplayName}'.";
            case "guest":
                return StartTestGuest();
            case "fair":
                // vb_gc_travel fair: holds the Travellers' Fair today whatever the weekday (tester); it still needs the meadow and the hours
                _fairForced = true;
                _fairDay = -1;
                TickFair();
                return DescribeFair();
            case "sad":
            {
                // vb_gc_travel sad: the first independent child comes back low, as after a trip with no sales (tester)
                var low = GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault(p => p.IsIndependent);
                if (low == null)
                    return "No independent child found.";
                _state.SadUntilTotalDay[low.ChildNpcId] = Today + SadDays;
                return $"'{low.DisplayName}' is low until day {Today + SadDays}. cheered={string.Join(",", _state.Cheered)}";
            }
            case "passport":
            {
                // vb_gc_travel passport [stamps]: opens the first independent child's passport; a number adds test stamps first
                var owner = GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault(p => p.IsIndependent);
                if (owner == null)
                    return "No independent child found.";
                int extra = args.Length > 1 && int.TryParse(args[1], out int wanted) ? Math.Clamp(wanted, 0, 40) : 0;
                string[] farms = { "Girasol", "Las Lomas", "Arroyo", "Dos Rios", "El Roble", "Luna Clara", "Trigal" };
                string[] hosts = { "Alma", "Mika", "Rosa", "Bruno", "Sara", "Nilo", "Ines" };
                for (int i = 0; i < extra; i++)
                {
                    bool crown = i % 9 == 8;
                    AddStamp(new TravelStamp
                    {
                        ChildNpcId = owner.ChildNpcId, Farm = crown ? string.Empty : farms[i % farms.Length], Farmer = crown ? string.Empty : hosts[i % hosts.Length],
                        TotalDay = Math.Max(0, Today - (extra - i) * 5), Gold = crown ? 0 : (i % 4 == 3 ? 0 : 18500 + i * 7350), Kinds = 1 + i % 6,
                        Real = i % 3 == 1, Crown = crown,
                    });
                }
                Game1.activeClickableMenu = new TravelPassportMenu(owner.ChildNpcId, owner.DisplayName, _state.Passport);
                return $"Passport opened for '{owner.DisplayName}' ({_state.Passport.Count} stamps).";
            }
            case "farewell":
            {
                // vb_gc_travel farewell: the first independent child says goodbye by the door and walks to the road now (tester)
                var walker = GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault(p => p.IsIndependent);
                if (walker == null)
                    return "No independent child found.";
                EndFarewell();
                _farewellChildId = walker.ChildNpcId;
                return $"'{walker.DisplayName}' waits by the door until {FarewellLastTime} (single player, farmer on the farm). at={_farewellNpc?.TilePoint}";
            }
            case "note":
                // vb_gc_travel note <text>: says whether a handwritten note may travel, and what is left of it (tester)
                {
                    string cleaned = TravelNoteFilter.Clean(string.Join(" ", args.Skip(1)));
                    return $"note '{cleaned}' ok={TravelNoteFilter.IsAcceptable(cleaned)}";
                }
            case "sync":
                SendSavedWork();
                AskForNews();
                TryReceiveGuest();
                return "Sent the pending work and asked the server for news and visits.";
            default:
                return $"connection={_consent.OnlineEnabled}, guests={_consent.ReceiveGuests}, completed={_state.TripsCompleted}, "
                    + $"reports={_state.PendingReports.Count}, acks={_state.PendingAcks.Count}, returned={_state.ReturnedGoods.Sum(g => g.Count)}\n"
                    + string.Join("\n", _state.Trips.Select(t => $"  trip {t.TripId[..6]} {t.ChildNpcId} away {t.DepartTotalDay}-{t.ReturnTotalDay} (today {Today}) online={t.Online} uploaded={t.Uploaded} goods={string.Join(",", t.Goods.Select(g => $"{g.Id}x{g.Count}"))}"))
                    + DescribeGuest();
        }
    }
}
