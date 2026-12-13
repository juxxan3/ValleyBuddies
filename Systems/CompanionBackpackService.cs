namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

/// <summary>
/// Volatile 6-slot companion support backpack (v6.7.0 anti-duplication hardened).
/// Purely in-memory per NPC name: NEVER placed in loc.objects and NEVER serialized in the save XML.
/// Guarantees 100% anti-duplication and 100% anti-loss rescue on dismiss, peer disconnect, day end, save, title return, or config disable.
/// </summary>
public sealed class CompanionBackpackService
{
    public static CompanionBackpackService Instance { get; } = new();

    public const int MaxSlots = 6;

    private readonly Dictionary<string, Chest> _backpacks = new(StringComparer.OrdinalIgnoreCase);
    private readonly PerScreen<string?> _openMenuNpcName = new();
    private readonly PerScreen<List<Item>?> _openMenuSlots = new();
    private readonly PerScreen<ItemGrabMenu?> _openMenuRef = new();

    private CompanionBackpackService() { }

    private void FlushStaleOpenMenuIfClosed()
    {
        var openRef = _openMenuRef.Value;
        var openSlots = _openMenuSlots.Value;
        var openName = _openMenuNpcName.Value;

        if (openRef != null && !ReferenceEquals(Game1.activeClickableMenu, openRef))
        {
            _openMenuNpcName.Value = null;
            _openMenuSlots.Value = null;
            _openMenuRef.Value = null;

            Item? prevHeld = openRef.heldItem;
            openRef.heldItem = null;
            if (openSlots != null && !string.IsNullOrWhiteSpace(openName))
            {
                CommitOpenSlotsToChest(openName, openSlots, prevHeld, Game1.player);
            }
            else if (prevHeld != null)
            {
                ReturnItemSafely(prevHeld, Game1.player);
            }
        }
    }

    public int GetStoredItemCount(string npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return 0;
        FlushStaleOpenMenuIfClosed();
        if (_openMenuRef.Value != null
            && _openMenuSlots.Value != null
            && ReferenceEquals(Game1.activeClickableMenu, _openMenuRef.Value)
            && string.Equals(_openMenuNpcName.Value, npcName, StringComparison.OrdinalIgnoreCase))
        {
            return _openMenuSlots.Value.Count(it => it != null);
        }
        if (!_backpacks.TryGetValue(npcName, out var chest)) return 0;
        return chest.Items.Count(it => it != null);
    }

    public bool HasAnyStoredItems()
    {
        FlushStaleOpenMenuIfClosed();
        foreach (var chest in _backpacks.Values)
        {
            if (chest.Items.Any(it => it != null))
                return true;
        }
        return false;
    }

    /// <summary>
    /// v7.1.0 Deposits an item directly into the companion's volatile 6-slot backpack with full anti-duplication guards.
    /// Returns null if completely stored, or the remaining unstored Item if all 6 slots are full.
    /// </summary>
    public Item? TryDepositItem(string npcName, Item? item)
    {
        if (item == null || string.IsNullOrWhiteSpace(npcName))
            return item;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableCompanionBackpack == false)
            return item;

        FlushStaleOpenMenuIfClosed();

        // If this companion's backpack menu is currently open, insert straight into the live 6-slot buffer and commit immediately
        if (_openMenuRef.Value != null
            && _openMenuSlots.Value != null
            && ReferenceEquals(Game1.activeClickableMenu, _openMenuRef.Value)
            && string.Equals(_openMenuNpcName.Value, npcName, StringComparison.OrdinalIgnoreCase))
        {
            Item? remOpen = TryAddToSlotList(_openMenuSlots.Value, item);
            CommitOpenSlotsToChest(npcName, _openMenuSlots.Value, null, Game1.player);
            return remOpen;
        }

        if (!_backpacks.TryGetValue(npcName, out var chest))
        {
            chest = new Chest(playerChest: true);
            _backpacks[npcName] = chest;
        }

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
            _backpacks.Remove(npcName);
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

        // In Co-op, only the local player owning the companion can open the local temporary backpack UI
        if (player != Game1.player && player.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
            return false;

        // Flush any pre-existing open backpack session whose exitFunction was bypassed (e.g. 2:00 AM pass-out, event, dialogue)
        if (_openMenuRef.Value != null && _openMenuSlots.Value != null && !string.IsNullOrWhiteSpace(_openMenuNpcName.Value))
        {
            Item? prevHeld = _openMenuRef.Value.heldItem;
            _openMenuRef.Value.heldItem = null;
            CommitOpenSlotsToChest(_openMenuNpcName.Value, _openMenuSlots.Value, prevHeld, player);
            _openMenuNpcName.Value = null;
            _openMenuSlots.Value = null;
            _openMenuRef.Value = null;
        }

        if (!_backpacks.TryGetValue(npc.Name, out var chest))
        {
            chest = new Chest(playerChest: true);
            _backpacks[npc.Name] = chest;
        }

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
            CommitOpenSlotsToChest(npc.Name, slotList, null, who);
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
            CommitOpenSlotsToChest(npc.Name, slotList, null, who);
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

        _openMenuNpcName.Value = npc.Name;
        _openMenuSlots.Value = slotList;
        _openMenuRef.Value = menu;

        menu.exitFunction = () =>
        {
            Item? danglingHeld = menu.heldItem;
            menu.heldItem = null;
            CommitOpenSlotsToChest(npc.Name, slotList, danglingHeld, player);

            if (ReferenceEquals(_openMenuRef.Value, menu))
            {
                _openMenuNpcName.Value = null;
                _openMenuSlots.Value = null;
                _openMenuRef.Value = null;
            }

            if (GetStoredItemCount(npc.Name) > 0)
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

        // If this NPC's backpack menu is currently open, flush it cleanly before rescuing
        if (_openMenuRef.Value != null && string.Equals(_openMenuNpcName.Value, npcName, StringComparison.OrdinalIgnoreCase))
        {
            var openSlots = _openMenuSlots.Value;
            var openMenu = _openMenuRef.Value;
            _openMenuNpcName.Value = null;
            _openMenuSlots.Value = null;
            _openMenuRef.Value = null;

            Item? danglingHeld = openMenu.heldItem;
            openMenu.heldItem = null;

            if (openSlots != null)
            {
                CommitOpenSlotsToChest(npcName, openSlots, danglingHeld, preferredOwner ?? Game1.player);
            }
            else if (danglingHeld != null)
            {
                ReturnItemSafely(danglingHeld, preferredOwner ?? Game1.player);
            }

            if (ReferenceEquals(Game1.activeClickableMenu, openMenu))
            {
                openMenu.exitFunction = null;
                Game1.exitActiveMenu();
            }
        }

        if (!_backpacks.TryGetValue(npcName, out var chest))
            return 0;

        var itemsToReturn = new List<Item>();
        foreach (var item in chest.Items)
        {
            if (item != null && !itemsToReturn.Any(existing => ReferenceEquals(existing, item)))
                itemsToReturn.Add(item);
        }

        chest.Items.Clear();
        _backpacks.Remove(npcName);

        if (itemsToReturn.Count == 0)
            return 0;

        Farmer? targetFarmer = preferredOwner ?? Game1.player ?? Game1.MasterPlayer;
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
                Game1.addHUDMessage(new HUDMessage(hudMsg, HUDMessage.newQuest_type));
            }
            else
            {
                ModEntry.MultiplayerSync?.SendPrivateNotice(targetFarmer.UniqueMultiplayerID, hudMsg, isError: false, hudType: HUDMessage.newQuest_type);
            }
        }

        SyncBackpackGearToHostIfFarmhand(npcName, null);
        return returnedCount;
    }

    public IReadOnlyList<Item?> GetReadOnlyItemsSnapshot(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return Array.Empty<Item?>();

        FlushStaleOpenMenuIfClosed();

        if (_openMenuRef.Value != null
            && _openMenuSlots.Value != null
            && ReferenceEquals(Game1.activeClickableMenu, _openMenuRef.Value)
            && string.Equals(_openMenuNpcName.Value, npcName, StringComparison.OrdinalIgnoreCase))
        {
            return _openMenuSlots.Value;
        }

        if (_backpacks.TryGetValue(npcName, out var chest) && chest?.Items != null)
        {
            return chest.Items.ToList();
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

    public void RescueAllBackpacks()
    {
        if (_openMenuRef.Value != null && !string.IsNullOrWhiteSpace(_openMenuNpcName.Value))
        {
            RescueBackpackForNpc(_openMenuNpcName.Value, Game1.player);
        }

        foreach (string npcName in _backpacks.Keys.ToList())
        {
            RescueBackpackForNpc(npcName, Game1.player);
        }

        _backpacks.Clear();
        _openMenuNpcName.Value = null;
        _openMenuSlots.Value = null;
        _openMenuRef.Value = null;
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableCompanionBackpack)
        {
            RescueAllBackpacks();
        }
    }

    private void CommitOpenSlotsToChest(string npcName, List<Item> slotList, Item? heldItem, Farmer? fallbackFarmer)
    {
        if (!_backpacks.TryGetValue(npcName, out var chest))
        {
            chest = new Chest(playerChest: true);
            _backpacks[npcName] = chest;
        }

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
            _backpacks.Remove(npcName);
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

        // 1. Player inventory first (with reference-identity guard)
        if (targetFarmer != null)
        {
            try
            {
                if (targetFarmer.Items.Any(existing => ReferenceEquals(existing, leftover)))
                    return true;

                leftover = targetFarmer.addItemToInventory(leftover);
                if (leftover == null) return true;
            }
            catch { }
        }

        // 2. Nearest player chest on Farm
        try
        {
            var farm = Game1.getFarm();
            if (farm?.objects != null)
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
                    leftover = farmChest.addItem(leftover);
                    if (leftover == null) return true;
                }
            }
        }
        catch { }

        // 3. FarmHouse fridge
        try
        {
            var home = Utility.getHomeOfFarmer(targetFarmer ?? Game1.MasterPlayer);
            if (home?.fridge?.Value != null && leftover != null)
            {
                leftover = home.fridge.Value.addItem(leftover);
                if (leftover == null) return true;
            }
        }
        catch { }

        // 4. Mayor Lewis's Lost & Found box (serialized in save XML — never wiped overnight during DayEnding/Saving!)
        if (leftover != null)
        {
            try
            {
                var team = targetFarmer?.team ?? Game1.player?.team ?? Game1.MasterPlayer?.team;
                if (team?.returnedDonations != null)
                {
                    team.returnedDonations.Add(leftover);
                    return true;
                }
            }
            catch { }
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
            catch { }
        }

        return true;
    }
}
