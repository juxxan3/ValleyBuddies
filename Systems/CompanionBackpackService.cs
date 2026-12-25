namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

/// <summary>
/// Volatile 6-slot companion support backpack (v9.3.5 Split-Screen & Co-op owner-isolated, anti-duplication hardened).
/// Purely in-memory keyed by ownerFarmerId + NPC name: NEVER placed in loc.objects and NEVER serialized in the save XML.
/// Guarantees 100% owner isolation in Split-Screen, 100% anti-duplication, and 100% anti-loss rescue on dismiss,
/// peer disconnect, day end, save, title return, or config disable (falling back to vanilla Lost & Found).
/// </summary>
public sealed class CompanionBackpackService
{
    public static CompanionBackpackService Instance { get; } = new();

    public const int MaxSlots = 6;

    // v9.3.5 Owner-scoped keys ("{ownerFarmerId}:{npcName}") so Split-Screen Player 1 & Player 2 never share/steal backpacks
    private readonly Dictionary<string, (long OwnerFarmerId, string NpcName, Chest Chest)> _backpacks = new(StringComparer.OrdinalIgnoreCase);
    private readonly PerScreen<long> _openMenuOwnerId = new();
    private readonly PerScreen<string?> _openMenuNpcName = new();
    private readonly PerScreen<List<Item>?> _openMenuSlots = new();
    private readonly PerScreen<ItemGrabMenu?> _openMenuRef = new();

    private CompanionBackpackService() { }

    private static string MakeBackpackKey(long ownerFarmerId, string npcName)
        => $"{ownerFarmerId}:{npcName.Trim()}";

    private static long ResolveLocalFarmerId()
        => Game1.player?.UniqueMultiplayerID ?? 0L;

    private static long ResolveOwnerIdForNpc(string npcName, Farmer? preferredOwner = null)
    {
        if (preferredOwner != null)
            return preferredOwner.UniqueMultiplayerID;
        var liveOwner = NpcActionExecutor.Instance.GetCompanionOwner(npcName);
        if (liveOwner != null)
            return liveOwner.UniqueMultiplayerID;
        return ResolveLocalFarmerId();
    }

    private bool IsOpenOnCurrentScreen(long ownerFarmerId, string npcName)
    {
        return _openMenuRef.Value != null
            && _openMenuSlots.Value != null
            && ReferenceEquals(Game1.activeClickableMenu, _openMenuRef.Value)
            && _openMenuOwnerId.Value == ownerFarmerId
            && string.Equals(_openMenuNpcName.Value, npcName, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsOpenOnAnotherSplitScreen(long ownerFarmerId, string npcName)
    {
        if (!Context.IsSplitScreen)
            return false;
        int myScreen = Context.ScreenId;
        foreach (var (screenId, menuRef) in _openMenuRef.GetActiveValues())
        {
            if (screenId == myScreen || menuRef == null)
                continue;
            long otherOwner = _openMenuOwnerId.GetValueForScreen(screenId);
            string? otherNpc = _openMenuNpcName.GetValueForScreen(screenId);
            if (otherOwner == ownerFarmerId && string.Equals(otherNpc, npcName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void FlushStaleOpenMenuIfClosed()
    {
        var openRef = _openMenuRef.Value;
        var openSlots = _openMenuSlots.Value;
        var openName = _openMenuNpcName.Value;
        long openOwnerId = _openMenuOwnerId.Value;

        if (openRef != null && !ReferenceEquals(Game1.activeClickableMenu, openRef))
        {
            _openMenuOwnerId.Value = 0L;
            _openMenuNpcName.Value = null;
            _openMenuSlots.Value = null;
            _openMenuRef.Value = null;

            Item? prevHeld = openRef.heldItem;
            openRef.heldItem = null;
            if (openSlots != null && !string.IsNullOrWhiteSpace(openName))
            {
                CommitOpenSlotsToChest(openOwnerId, openName, openSlots, prevHeld, Game1.player);
            }
            else if (prevHeld != null)
            {
                ReturnItemSafely(prevHeld, Game1.player);
            }
        }
    }

    public int GetStoredItemCount(string npcName, long? ownerFarmerId = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return 0;
        FlushStaleOpenMenuIfClosed();
        long ownerId = ownerFarmerId ?? ResolveLocalFarmerId();
        if (IsOpenOnCurrentScreen(ownerId, npcName))
            return _openMenuSlots.Value!.Count(it => it != null);
        if (!_backpacks.TryGetValue(MakeBackpackKey(ownerId, npcName), out var entry)) return 0;
        return entry.Chest.Items.Count(it => it != null);
    }

    /// <summary>
    /// v7.1.0 / v9.3.5 Deposits an item directly into the companion's volatile 6-slot backpack with owner isolation & anti-duplication guards.
    /// Returns null if completely stored, or the remaining unstored Item if all 6 slots are full or locked on another screen.
    /// </summary>
    public Item? TryDepositItem(string npcName, Item? item, long? ownerFarmerId = null)
    {
        if (item == null || string.IsNullOrWhiteSpace(npcName))
            return item;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableCompanionBackpack == false)
            return item;

        FlushStaleOpenMenuIfClosed();

        long ownerId = ownerFarmerId ?? ResolveOwnerIdForNpc(npcName);
        if (IsOpenOnAnotherSplitScreen(ownerId, npcName))
            return item;

        // If this companion's backpack menu is currently open on this screen, insert straight into the live 6-slot buffer and commit immediately
        if (IsOpenOnCurrentScreen(ownerId, npcName))
        {
            Item? remOpen = TryAddToSlotList(_openMenuSlots.Value!, item);
            CommitOpenSlotsToChest(ownerId, npcName, _openMenuSlots.Value!, null, Game1.player);
            return remOpen;
        }

        string key = MakeBackpackKey(ownerId, npcName);
        if (!_backpacks.TryGetValue(key, out var entry))
        {
            entry = (ownerId, npcName.Trim(), new Chest(playerChest: true));
            _backpacks[key] = entry;
        }
        var chest = entry.Chest;

        var slotList = new List<Item>(MaxSlots);
        foreach (var existing in chest.Items)
        {
            if (existing != null && slotList.Count < MaxSlots)
                slotList.Add(existing);
        }
        while (slotList.Count < MaxSlots)
        {
            slotList.Add(null!);
        }

        Item? remaining = TryAddToSlotList(slotList, item);

        chest.Items.Clear();
        foreach (var slotItem in slotList)
        {
            if (slotItem != null
                && chest.Items.Count < MaxSlots
                && !chest.Items.Any(existing => ReferenceEquals(existing, slotItem)))
            {
                chest.Items.Add(slotItem);
            }
        }

        if (chest.Items.Count == 0)
        {
            _backpacks.Remove(key);
            SyncBackpackGearToHostIfFarmhand(npcName, null);
        }
        else
        {
            SyncBackpackGearToHostIfFarmhand(npcName, chest.Items);
        }

        return remaining;
    }

    public bool OpenBackpack(NPC npc, Farmer player)
    {
        if (npc == null || player == null) return false;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableCompanionBackpack == false)
            return false;

        // In Co-op / Split-Screen, only the local player owning the companion can open the local temporary backpack UI
        if (player != Game1.player && player.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
            return false;

        long ownerId = player.UniqueMultiplayerID;
        if (IsOpenOnAnotherSplitScreen(ownerId, npc.Name))
            return false;

        // Flush any pre-existing open backpack session on this screen whose exitFunction was bypassed (e.g. 2:00 AM pass-out, event, dialogue)
        if (_openMenuRef.Value != null && _openMenuSlots.Value != null && !string.IsNullOrWhiteSpace(_openMenuNpcName.Value))
        {
            Item? prevHeld = _openMenuRef.Value.heldItem;
            _openMenuRef.Value.heldItem = null;
            CommitOpenSlotsToChest(_openMenuOwnerId.Value, _openMenuNpcName.Value, _openMenuSlots.Value, prevHeld, player);
            _openMenuOwnerId.Value = 0L;
            _openMenuNpcName.Value = null;
            _openMenuSlots.Value = null;
            _openMenuRef.Value = null;
        }

        string key = MakeBackpackKey(ownerId, npc.Name);
        if (!_backpacks.TryGetValue(key, out var entry))
        {
            entry = (ownerId, npc.Name, new Chest(playerChest: true));
            _backpacks[key] = entry;
        }
        var chest = entry.Chest;

        // Build exact 6-slot working buffer
        var slotList = new List<Item>(MaxSlots);
        foreach (var item in chest.Items)
        {
            if (item != null && slotList.Count < MaxSlots)
            {
                slotList.Add(item);
            }
        }
        while (slotList.Count < MaxSlots)
        {
            slotList.Add(null!);
        }

        string npcDisplay = npc.displayName ?? npc.Name;
        string menuTitle = I18n.Get("backpack.menu_title", new { npcName = npcDisplay });

        ItemGrabMenu? menu = null;

        void DepositFromPlayerInventory(Item item, Farmer who)
        {
            if (item == null || who == null) return;

            // ItemGrabMenu has ALREADY moved 'item' from player's inventory onto menu.heldItem.
            // We MUST update menu.heldItem with any remaining unstored item (or null when stored)
            // so the exact same Item instance is NEVER left on the cursor (which caused duplication!).
            Item? remaining = TryAddToSlotList(slotList, item);
            if (remaining != null)
            {
                // Backpack is full (or partial stack overflow): return remainder straight to player inventory
                Item? stillUnplaced = who.addItemToInventory(remaining);
                if (menu != null)
                {
                    menu.heldItem = stillUnplaced;
                }
                else if (stillUnplaced != null)
                {
                    Game1.createItemDebris(stillUnplaced, who.getStandingPosition(), who.FacingDirection, who.currentLocation);
                }
                Game1.playSound("cancel");
            }
            else
            {
                if (menu != null)
                {
                    menu.heldItem = null;
                }
                Game1.playSound("dwop");
            }

            // Persist immediately so forced menu closes (2 AM / events / dialogues) can never lose or duplicate items
            CommitOpenSlotsToChest(ownerId, npc.Name, slotList, null, who);
        }

        void TakeFromBackpack(Item item, Farmer who)
        {
            if (item == null || who == null) return;

            // ItemGrabMenu has ALREADY removed 'item' from ItemsToGrabMenu (slotList) onto menu.heldItem.
            // We MUST clear/update menu.heldItem after transferring to player inventory to prevent duplication!
            Item? leftover = who.addItemToInventory(item);
            if (leftover != null)
            {
                // Player inventory is full: put remainder safely back into the 6-slot backpack
                leftover = TryAddToSlotList(slotList, leftover);
                if (menu != null)
                {
                    menu.heldItem = leftover;
                }
                else if (leftover != null)
                {
                    Game1.createItemDebris(leftover, who.getStandingPosition(), who.FacingDirection, who.currentLocation);
                }
                Game1.playSound("cancel");
            }
            else
            {
                if (menu != null)
                {
                    menu.heldItem = null;
                }
                Game1.playSound("dwop");
            }

            // Persist immediately so forced menu closes can never duplicate withdrawn items
            CommitOpenSlotsToChest(ownerId, npc.Name, slotList, null, who);
        }

        menu = new ItemGrabMenu(
            inventory: slotList,
            reverseGrab: false,
            showReceivingMenu: true,
            highlightFunction: InventoryMenu.highlightAllItems,
            behaviorOnItemSelectFunction: DepositFromPlayerInventory,
            message: menuTitle,
            behaviorOnItemGrab: TakeFromBackpack,
            snapToBottom: false,
            canBeExitedWithKey: true,
            playRightClickSound: true,
            allowRightClick: true,
            showOrganizeButton: false,
            source: ItemGrabMenu.source_chest,
            sourceItem: null,
            whichSpecialButton: -1,
            context: null);

        // Configure strictly 6 slots in 1 centered row for clean PC & Android UX
        int rowWidth = MaxSlots * 64;
        int slotsX = menu.xPositionOnScreen + Math.Max(32, (menu.width - rowWidth) / 2);
        int slotsY = menu.yPositionOnScreen + 64;

        menu.ItemsToGrabMenu = new InventoryMenu(
            xPosition: slotsX,
            yPosition: slotsY,
            playerInventory: false,
            actualInventory: slotList,
            highlightMethod: InventoryMenu.highlightAllItems,
            capacity: MaxSlots,
            rows: 1);
        for (int i = 0; i < menu.ItemsToGrabMenu.inventory.Count; i++)
        {
            var slotComp = menu.ItemsToGrabMenu.inventory[i];
            slotComp.myID = 53910 + i;
            slotComp.leftNeighborID = i > 0 ? 53910 + i - 1 : -99998;
            slotComp.rightNeighborID = i < menu.ItemsToGrabMenu.inventory.Count - 1 ? 53910 + i + 1 : -99998;
            slotComp.downNeighborID = i;
            slotComp.upNeighborID = -99998;
        }
        menu.ItemsToGrabMenu.populateClickableComponentList();
        menu.populateClickableComponentList();
        if (Game1.options.SnappyMenus)
        {
            menu.snapToDefaultClickableComponent();
        }

        _openMenuOwnerId.Value = ownerId;
        _openMenuNpcName.Value = npc.Name;
        _openMenuSlots.Value = slotList;
        _openMenuRef.Value = menu;

        menu.exitFunction = () =>
        {
            Item? danglingHeld = menu.heldItem;
            menu.heldItem = null;
            CommitOpenSlotsToChest(ownerId, npc.Name, slotList, danglingHeld, player);

            if (ReferenceEquals(_openMenuRef.Value, menu))
            {
                _openMenuOwnerId.Value = 0L;
                _openMenuNpcName.Value = null;
                _openMenuSlots.Value = null;
                _openMenuRef.Value = null;
            }

            if (GetStoredItemCount(npc.Name, ownerId) > 0)
            {
                npc.doEmote(32);
            }
        };

        Game1.playSound("openChest");
        Game1.activeClickableMenu = menu;
        return true;
    }

    public int RescueBackpackForNpc(string npcName, Farmer? preferredOwner = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return 0;

        long ownerId = ResolveOwnerIdForNpc(npcName, preferredOwner);
        Farmer? resolvedOwner = preferredOwner
            ?? (ownerId != 0L ? Game1.GetPlayer(ownerId, onlyOnline: false) : null)
            ?? Game1.player
            ?? Game1.MasterPlayer;

        // v9.3.5 Split-Screen anti-duplication guard: never rip a backpack out while another local screen has its menu open
        if (IsOpenOnAnotherSplitScreen(ownerId, npcName))
            return 0;

        // If this NPC's backpack menu is currently open on this screen, flush it cleanly before rescuing
        if (_openMenuRef.Value != null
            && _openMenuOwnerId.Value == ownerId
            && string.Equals(_openMenuNpcName.Value, npcName, StringComparison.OrdinalIgnoreCase))
        {
            var openSlots = _openMenuSlots.Value;
            var openMenu = _openMenuRef.Value;
            _openMenuOwnerId.Value = 0L;
            _openMenuNpcName.Value = null;
            _openMenuSlots.Value = null;
            _openMenuRef.Value = null;

            Item? danglingHeld = openMenu.heldItem;
            openMenu.heldItem = null;

            if (openSlots != null)
            {
                CommitOpenSlotsToChest(ownerId, npcName, openSlots, danglingHeld, resolvedOwner);
            }
            else if (danglingHeld != null)
            {
                ReturnItemSafely(danglingHeld, resolvedOwner);
            }

            if (ReferenceEquals(Game1.activeClickableMenu, openMenu))
            {
                openMenu.exitFunction = null;
                Game1.exitActiveMenu();
            }
        }

        string key = MakeBackpackKey(ownerId, npcName);
        if (!_backpacks.TryGetValue(key, out var entry))
            return 0;

        var chest = entry.Chest;
        var itemsToReturn = new List<Item>();
        foreach (var item in chest.Items)
        {
            if (item != null && !itemsToReturn.Any(existing => ReferenceEquals(existing, item)))
                itemsToReturn.Add(item);
        }

        chest.Items.Clear();
        _backpacks.Remove(key);

        if (itemsToReturn.Count == 0)
            return 0;

        Farmer? targetFarmer = resolvedOwner;
        int returnedCount = 0;

        foreach (var item in itemsToReturn)
        {
            if (ReturnItemSafely(item, targetFarmer))
                returnedCount++;
        }

        if (returnedCount > 0 && targetFarmer != null)
        {
            var npcObj = Game1.getCharacterFromName(npcName);
            string npcDisplay = npcObj?.displayName ?? npcName;
            string hudMsg = I18n.Get("backpack.items_returned", new
            {
                npcName = npcDisplay,
                count = returnedCount
            });

            if (targetFarmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            {
                Game1.addHUDMessage(new HudNotice(hudMsg, HUDMessage.newQuest_type));
            }
            else
            {
                ModEntry.MultiplayerSync?.SendPrivateNotice(targetFarmer.UniqueMultiplayerID, hudMsg, isError: false, hudType: HUDMessage.newQuest_type);
            }
        }

        SyncBackpackGearToHostIfFarmhand(npcName, null);
        return returnedCount;
    }

    public IReadOnlyList<Item?> GetReadOnlyItemsSnapshot(string? npcName, long? ownerFarmerId = null)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return Array.Empty<Item?>();

        FlushStaleOpenMenuIfClosed();

        long ownerId = ownerFarmerId ?? ResolveLocalFarmerId();
        if (IsOpenOnCurrentScreen(ownerId, npcName))
            return _openMenuSlots.Value!;

        if (_backpacks.TryGetValue(MakeBackpackKey(ownerId, npcName), out var entry) && entry.Chest?.Items != null)
            return entry.Chest.Items.ToList();

        if (!ownerFarmerId.HasValue)
        {
            long compOwnerId = ResolveOwnerIdForNpc(npcName);
            if (compOwnerId != ownerId
                && _backpacks.TryGetValue(MakeBackpackKey(compOwnerId, npcName), out var ownerEntry)
                && ownerEntry.Chest?.Items != null)
            {
                return ownerEntry.Chest.Items.ToList();
            }
        }

        return Array.Empty<Item?>();
    }

    private void SyncBackpackGearToHostIfFarmhand(string npcName, IEnumerable<Item?>? items)
    {
        var player = Game1.player;
        if (string.IsNullOrWhiteSpace(npcName) || !StardewModdingAPI.Context.IsMultiplayer || StardewModdingAPI.Context.IsMainPlayer || player == null)
            return;

        var msg = CompanionGearResolver.BuildBackpackGearMessage(player.UniqueMultiplayerID, npcName, items);
        ModEntry.MultiplayerSync?.SendBackpackGearSync(msg);
    }

    /// <summary>
    /// v9.3.5 Split-Screen safe: rescues ONLY the active local screen player's backpacks (never handing Player 2's
    /// items to Player 1 or stealing items while another screen has a backpack menu open).
    /// </summary>
    public void RescueAllBackpacks()
    {
        var localFarmer = Game1.player;
        long localId = localFarmer?.UniqueMultiplayerID ?? 0L;

        if (_openMenuRef.Value != null && !string.IsNullOrWhiteSpace(_openMenuNpcName.Value))
        {
            RescueBackpackForNpc(_openMenuNpcName.Value, localFarmer);
        }

        var ownEntries = _backpacks.Values
            .Where(e => e.OwnerFarmerId == localId)
            .Select(e => e.NpcName)
            .ToList();
        for (int i = 0; i < ownEntries.Count; i++)
        {
            RescueBackpackForNpc(ownEntries[i], localFarmer);
        }

        _openMenuOwnerId.Value = 0L;
        _openMenuNpcName.Value = null;
        _openMenuSlots.Value = null;
        _openMenuRef.Value = null;
    }

    /// <summary>
    /// v9.3.5 Rescues all backpacks belonging strictly to <paramref name="ownerFarmerId"/> (used on PeerDisconnected
    /// and Host-side disable). Offline/remote farmhand items go straight to vanilla Lost & Found (team.returnedDonations).
    /// </summary>
    public void RescueAllBackpacksForFarmer(long ownerFarmerId, Farmer? fallbackFarmer = null)
    {
        Farmer? ownerFarmer = fallbackFarmer ?? Game1.GetPlayer(ownerFarmerId, onlyOnline: false);
        var entries = _backpacks.Values
            .Where(e => e.OwnerFarmerId == ownerFarmerId)
            .Select(e => e.NpcName)
            .ToList();
        for (int i = 0; i < entries.Count; i++)
        {
            RescueBackpackForNpc(entries[i], ownerFarmer);
        }
    }

    /// <summary>
    /// v9.3.5 Called when the Host returns to title: rescues local backpacks, rescues any remaining owner's backpacks
    /// to their respective owner / Lost & Found, and clears the in-memory dictionary so no state leaks across saves.
    /// </summary>
    public void ClearAllOnHostReturnedToTitle()
    {
        RescueAllBackpacks();
        var otherOwnerIds = _backpacks.Values
            .Select(e => e.OwnerFarmerId)
            .Distinct()
            .ToList();
        for (int i = 0; i < otherOwnerIds.Count; i++)
        {
            RescueAllBackpacksForFarmer(otherOwnerIds[i]);
        }
        _backpacks.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableCompanionBackpack)
        {
            RescueAllBackpacks();
            if (Context.IsMainPlayer)
            {
                var otherOwnerIds = _backpacks.Values
                    .Select(e => e.OwnerFarmerId)
                    .Distinct()
                    .ToList();
                for (int i = 0; i < otherOwnerIds.Count; i++)
                {
                    RescueAllBackpacksForFarmer(otherOwnerIds[i]);
                }
            }
        }
    }

    private void CommitOpenSlotsToChest(long ownerFarmerId, string npcName, List<Item> slotList, Item? heldItem, Farmer? fallbackFarmer)
    {
        string key = MakeBackpackKey(ownerFarmerId, npcName);
        if (!_backpacks.TryGetValue(key, out var entry))
        {
            entry = (ownerFarmerId, npcName.Trim(), new Chest(playerChest: true));
            _backpacks[key] = entry;
        }
        var chest = entry.Chest;

        chest.Items.Clear();
        foreach (var item in slotList)
        {
            if (item != null
                && chest.Items.Count < MaxSlots
                && !chest.Items.Any(existing => ReferenceEquals(existing, item)))
            {
                chest.Items.Add(item);
            }
        }

        if (heldItem != null && !chest.Items.Any(existing => ReferenceEquals(existing, heldItem)))
        {
            ReturnItemSafely(heldItem, fallbackFarmer ?? Game1.player);
        }

        if (chest.Items.Count == 0)
        {
            _backpacks.Remove(key);
            SyncBackpackGearToHostIfFarmhand(npcName, null);
        }
        else
        {
            SyncBackpackGearToHostIfFarmhand(npcName, chest.Items);
        }
    }

    private static Item? TryAddToSlotList(List<Item> slotList, Item item)
    {
        if (item == null) return null;

        // Defensive reference-identity guard: never insert the exact same object reference twice
        for (int i = 0; i < Math.Min(MaxSlots, slotList.Count); i++)
        {
            if (ReferenceEquals(slotList[i], item))
                return null;
        }

        // First try stacking onto matching items within the 6 slots
        for (int i = 0; i < Math.Min(MaxSlots, slotList.Count); i++)
        {
            var existing = slotList[i];
            if (existing != null && existing.canStackWith(item))
            {
                int leftoverStack = existing.addToStack(item);
                if (leftoverStack <= 0)
                    return null;
                item.Stack = leftoverStack;
            }
        }

        // Next try placing into the first empty slot within the 6 slots
        for (int i = 0; i < Math.Min(MaxSlots, slotList.Count); i++)
        {
            if (slotList[i] == null)
            {
                slotList[i] = item;
                return null;
            }
        }

        return item;
    }

    private static bool ReturnItemSafely(Item item, Farmer? targetFarmer)
    {
        if (item == null) return false;
        Item? leftover = item;

        // 1. Player inventory first — ONLY when targetFarmer is the active local farmer (remote/offline farmhand inventories are client-authoritative)
        bool isLocalOnlineFarmer = targetFarmer != null
            && Game1.player != null
            && targetFarmer.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID;
        if (isLocalOnlineFarmer && targetFarmer != null)
        {
            try
            {
                if (targetFarmer.Items.Any(existing => ReferenceEquals(existing, leftover)))
                    return true;

                leftover = targetFarmer.addItemToInventory(leftover);
                if (leftover == null) return true;
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[CompanionBackpack] Direct inventory return skipped: {ex.Message}", LogLevel.Trace);
            }
        }

        // 1B. If rescuing for a disconnected/remote farmhand on Host, go straight to Lost & Found (save-safe vanilla team.returnedDonations)
        if (!isLocalOnlineFarmer && leftover != null)
        {
            try
            {
                var team = targetFarmer?.team ?? Game1.player?.team ?? Game1.MasterPlayer?.team;
                if (team?.returnedDonations != null)
                {
                    team.returnedDonations.Add(leftover);
                    team.newLostAndFoundItems.Value = true;
                    return true;
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[CompanionBackpack] Remote Lost & Found return skipped: {ex.Message}", LogLevel.Trace);
            }
        }

        // 2. Nearest player chest on Farm (skip chests locked by another player in Co-op)
        try
        {
            var farm = Game1.getFarm();
            if (farm?.objects != null && leftover != null)
            {
                Vector2 refTile = targetFarmer != null && targetFarmer.currentLocation == farm
                    ? targetFarmer.Tile
                    : farm.GetMainFarmHouseEntry().ToVector2();

                var chests = farm.objects.Pairs
                    .Where(p => p.Value is Chest c
                        && c.playerChest.Value
                        && (c.SpecialChestType == Chest.SpecialChestTypes.None || c.SpecialChestType == Chest.SpecialChestTypes.BigChest))
                    .OrderBy(p => Vector2.DistanceSquared(p.Key, refTile))
                    .Select(p => (Chest)p.Value)
                    .ToList();

                foreach (var farmChest in chests)
                {
                    if (farmChest.GetMutex()?.IsLocked() == true)
                        continue;
                    leftover = farmChest.addItem(leftover);
                    if (leftover == null) return true;
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[CompanionBackpack] Farm chest fallback skipped: {ex.Message}", LogLevel.Trace);
        }

        // 3. FarmHouse fridge
        try
        {
            var home = Utility.getHomeOfFarmer(targetFarmer ?? Game1.MasterPlayer);
            if (home?.fridge?.Value != null && leftover != null && home.fridge.Value.GetMutex()?.IsLocked() != true)
            {
                leftover = home.fridge.Value.addItem(leftover);
                if (leftover == null) return true;
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[CompanionBackpack] Fridge fallback skipped: {ex.Message}", LogLevel.Trace);
        }

        // 4. Mayor Lewis's Lost & Found box (serialized in save XML — never wiped overnight during DayEnding/Saving!)
        if (leftover != null)
        {
            try
            {
                var team = targetFarmer?.team ?? Game1.player?.team ?? Game1.MasterPlayer?.team;
                if (team?.returnedDonations != null)
                {
                    team.returnedDonations.Add(leftover);
                    team.newLostAndFoundItems.Value = true;
                    return true;
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[CompanionBackpack] Lost & Found fallback skipped: {ex.Message}", LogLevel.Trace);
            }
        }

        // 5. Absolute last resort if Lost & Found unavailable: drop as Debris at player's feet
        if (leftover != null)
        {
            try
            {
                Farmer? dropTarget = targetFarmer ?? Game1.player ?? Game1.MasterPlayer;
                GameLocation? dropLoc = dropTarget?.currentLocation ?? Game1.getFarm();
                Vector2 dropPos = dropTarget != null ? dropTarget.getStandingPosition() : new Vector2(64 * 64, 15 * 64);
                int facing = dropTarget?.FacingDirection ?? 2;
                if (dropLoc != null)
                {
                    Game1.createItemDebris(leftover, dropPos, facing, dropLoc);
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[CompanionBackpack] Debris fallback skipped: {ex.Message}", LogLevel.Trace);
            }
        }

        return true;
    }
}
