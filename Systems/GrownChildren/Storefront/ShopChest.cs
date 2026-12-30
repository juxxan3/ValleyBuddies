using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.Menus;
using StardewValley.Network;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>The box where the parent leaves what they want their child to sell. What has not been sold can be taken back at any time.</summary>
internal static class ShopChest
{
    private const int Slots = 12, FirstSlot = 53960;

    private static readonly PerScreen<ItemGrabMenu?> Shown = new();

    /// <summary>Whether its lid is up on this screen.</summary>
    internal static bool IsOpen => Shown.Value is { } menu && ReferenceEquals(Game1.activeClickableMenu, menu);

    internal static void Open(GrownChildProfile child)
    {
        Farmer me = Game1.player;
        if (child.OwnerFarmerId != me.UniqueMultiplayerID)
        {
            Game1.drawObjectDialogue(I18n.Get("shop.child.box.other", new { playerName = Game1.GetPlayer(child.OwnerFarmerId)?.Name ?? string.Empty }));
            return;
        }
        if (ShopBook.Of(child) is not { } book || ShopBook.Box(child, create: true) is not { } box || ShopBook.LockOf(child) is not { } padlock)
        {
            Game1.drawObjectDialogue(I18n.Get("shop.child.closed", new { childName = child.DisplayName }));
            return;
        }
        padlock.RequestLock(() =>
        {
            Game1.playSound("openBox");
            Show(child, book, box, padlock, null);
        });
    }

    private static void Show(GrownChildProfile child, ShopBook book, Inventory box, NetMutex padlock, Item? inHand)
    {
        Farmer me = Game1.player;
        Tidy(box);
        var menu = new ItemGrabMenu(
            inventory: box,
            reverseGrab: false,
            showReceivingMenu: true,
            highlightFunction: static item => ShopBook.CanSell(item),
            behaviorOnItemSelectFunction: (item, _) => Put(child, book, box, padlock, item),
            message: I18n.Get("shop.child.box.title", new { childName = child.DisplayName }),
            behaviorOnItemGrab: (item, _) => Take(child, book, box, padlock, item),
            snapToBottom: false,
            canBeExitedWithKey: true,
            playRightClickSound: true,
            allowRightClick: true,
            showOrganizeButton: false,
            source: ItemGrabMenu.source_chest,
            sourceItem: null,
            whichSpecialButton: -1,
            context: null);
        menu.ItemsToGrabMenu = new InventoryMenu(
            xPosition: menu.xPositionOnScreen + Math.Max(32, (menu.width - Slots * 64) / 2),
            yPosition: menu.yPositionOnScreen + 64,
            playerInventory: false,
            actualInventory: box,
            highlightMethod: InventoryMenu.highlightAllItems,
            capacity: Slots,
            rows: 1);
        for (int i = 0; i < menu.ItemsToGrabMenu.inventory.Count; i++)
        {
            ClickableComponent slot = menu.ItemsToGrabMenu.inventory[i];
            (slot.myID, slot.leftNeighborID, slot.rightNeighborID) = (FirstSlot + i, i > 0 ? FirstSlot + i - 1 : -99998, i < Slots - 1 ? FirstSlot + i + 1 : -99998);
            (slot.downNeighborID, slot.upNeighborID) = (i, -99998);
        }
        menu.ItemsToGrabMenu.populateClickableComponentList();
        menu.populateClickableComponentList();
        if (Game1.options.SnappyMenus)
            menu.snapToDefaultClickableComponent();
        menu.heldItem = inHand;
        menu.exitFunction = () =>
        {
            padlock.ReleaseLock();
            ShopShelf.LookAgain();
            // the first time, what happens next is told
            if (box.Any(ShopBook.CanSell) && me.modData.TryAdd("juxxan3.ValleyBuddies/shopBox", "1"))
                Game1.addHUDMessage(new HUDMessage(I18n.Get("shop.child.hud.box", new { childName = child.DisplayName }), HUDMessage.newQuest_type) { timeLeft = 7500f });
        };
        Game1.activeClickableMenu = Shown.Value = menu;
    }

    private static void Tidy(Inventory box)
    {
        for (int i = box.Count - 1; i >= 0; i--)
        {
            if (box[i] == null)
                box.RemoveAt(i);
        }
    }

    /// <summary>From the backpack to the box. The game has already taken it out of the backpack.</summary>
    private static void Put(GrownChildProfile child, ShopBook book, Inventory box, NetMutex padlock, Item item)
    {
        Farmer me = Game1.player;
        item.Stack = Math.Max(1, item.Stack);
        foreach (Item there in box)
        {
            if (there?.canStackWith(item) != true)
                continue;
            item.Stack = there.addToStack(item);
            if (item.Stack <= 0)
                break;
        }
        Item? left = item.Stack > 0 ? item : null;
        if (left != null && box.Count < Slots)
        {
            box.Add(left);
            left = null;
        }
        if (left == null)
            me.removeItemFromInventory(item);
        else
            left = me.addItemToInventory(left);
        Game1.playSound(left == null ? "dwop" : "cancel");
        Again(child, book, box, padlock, left);
    }

    /// <summary>From the box to the backpack.</summary>
    private static void Take(GrownChildProfile child, ShopBook book, Inventory box, NetMutex padlock, Item item)
    {
        Farmer me = Game1.player;
        if (!me.couldInventoryAcceptThisItem(item))
        {
            Game1.playSound("cancel");
            return;
        }
        box.Remove(item);
        Tidy(box);
        Item? left = me.addItemToInventory(item);
        Game1.playSound("dwop");
        Again(child, book, box, padlock, left);
    }

    private static void Again(GrownChildProfile child, ShopBook book, Inventory box, NetMutex padlock, Item? inHand)
    {
        int snapped = Game1.activeClickableMenu?.currentlySnappedComponent?.myID ?? -1;
        Show(child, book, box, padlock, inHand);
        if (snapped == -1 || Game1.activeClickableMenu is not { } menu)
            return;
        menu.currentlySnappedComponent = menu.getComponentWithID(snapped);
        menu.snapCursorToCurrentSnappedComponent();
    }
}
