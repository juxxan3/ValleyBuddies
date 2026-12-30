using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.Menus;
using StardewValley.Network;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>
/// The box where the parent leaves what they want their child to sell. What has not been sold can be taken back at any time. Everybody can
/// also leave something there as a present, and then the money is for the child.
/// </summary>
internal static class ShopChest
{
    private const int Slots = 12, FirstSlot = 53960;

    private sealed record Chest(GrownChildProfile Child, Inventory Box, NetMutex Lock, bool IsGift);

    private static readonly PerScreen<ItemGrabMenu?> Shown = new();

    /// <summary>Whether its lid is up on this screen.</summary>
    internal static bool IsOpen => Shown.Value is { } menu && ReferenceEquals(Game1.activeClickableMenu, menu);

    private static string T(string key, object tokens) => I18n.Get("shop.child." + key, tokens);

    /// <summary>The box on the floor is for both things, so the first question is who the money is for.</summary>
    internal static void Ask(GrownChildProfile child)
    {
        bool isMine = child.OwnerFarmerId == Game1.player.UniqueMultiplayerID;
        if ((ShopFolk.Keeper(child) ?? FamilyLife.NpcOf(child)) is not { } who)
        {
            Open(child, !isMine);
            return;
        }
        Dictionary<string, object> tokens = ShopTalk.Tokens(child, who);
        var answers = new List<(string, string)> { ("shop_gift", T("box.ask.gift", tokens)), ("shop_leave", T("box.ask.close", tokens)) };
        if (isMine)
            answers.Insert(0, ("shop_sell", T("box.ask.mine", tokens)));
        ShopTalk.Ask(who, T("box.ask", tokens), answers, key =>
        {
            if (key != "shop_leave")
                Open(child, key == "shop_gift");
        });
    }

    internal static void Open(GrownChildProfile child, bool isGift)
    {
        Farmer me = Game1.player;
        if (!isGift && child.OwnerFarmerId != me.UniqueMultiplayerID)
        {
            Game1.drawObjectDialogue(I18n.Get("shop.child.box.other", new { playerName = Game1.GetPlayer(child.OwnerFarmerId)?.Name ?? string.Empty }));
            return;
        }
        if (ShopBook.Of(child) == null || (isGift ? ShopStore.Gifts(child, create: true) : ShopBook.Box(child, create: true)) is not { } box || (isGift ? ShopStore.GiftLock(child) : ShopBook.LockOf(child)) is not { } padlock)
        {
            Game1.drawObjectDialogue(I18n.Get("shop.child.closed", new { childName = child.DisplayName }));
            return;
        }
        padlock.RequestLock(() =>
        {
            Game1.playSound("openBox");
            Show(new Chest(child, box, padlock, isGift), null);
        });
    }

    private static void Show(Chest chest, Item? inHand)
    {
        Farmer me = Game1.player;
        (GrownChildProfile child, Inventory box, NetMutex padlock, bool isGift) = chest;
        Tidy(box);
        var menu = new ItemGrabMenu(
            inventory: box,
            reverseGrab: false,
            showReceivingMenu: true,
            highlightFunction: isGift ? ShopStore.CanGive : ShopBook.CanSell,
            behaviorOnItemSelectFunction: (item, _) => Put(chest, item),
            message: I18n.Get(isGift ? "shop.child.box.gift.title" : "shop.child.box.title", new { childName = child.DisplayName }),
            behaviorOnItemGrab: (item, _) => Take(chest, item),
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
            if (isGift)
            {
                Give(chest);
                return;
            }
            // the first time, what happens next is told
            if (box.Any(ShopBook.CanSell) && me.modData.TryAdd("juxxan3.ValleyBuddies/shopBox", "1"))
                Game1.addHUDMessage(new HUDMessage(I18n.Get("shop.child.hud.box", new { childName = child.DisplayName }), HUDMessage.newQuest_type) { timeLeft = 7500f });
        };
        Game1.activeClickableMenu = Shown.Value = menu;
    }

    /// <summary>Whoever is in the shop says thank you, and the child puts everything in its place.</summary>
    private static void Give(Chest chest)
    {
        if (chest.Box.FirstOrDefault(static each => each != null) is not { } first)
            return;
        GrownChildProfile child = chest.Child;
        NPC? keeper = ShopFolk.Keeper(child);
        Dictionary<string, object> tokens = ShopTalk.Tokens(child, keeper);
        bool isMine = child.OwnerFarmerId == Game1.player.UniqueMultiplayerID;
        if (keeper == null || keeper is not Passerby && !isMine)
            Game1.addHUDMessage(new HUDMessage(T("hud.gift", tokens), HUDMessage.newQuest_type) { timeLeft = 6000f });
        if (keeper is Passerby)
            ShopFolk.Later(300, keeper, T("gift.partner", tokens), 3800);
        else if (keeper != null && isMine)
            ShopFolk.Later(300, keeper, T(first.Category == StardewValley.Object.FruitsCategory ? "gift.work" : "gift.thanks.v" + (1 + Game1.Date.TotalDays % 3), tokens), 3800);
        if (FamilyLife.NpcOf(child) is { } who && ShopFolk.Do("gift" + child.ChildNpcId) && Game1.player.friendshipData.ContainsKey(who.Name))
            Game1.player.changeFriendship(20, who);
        ShopBook.Send(child, "gift");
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
    private static void Put(Chest chest, Item item)
    {
        Inventory box = chest.Box;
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
        Again(chest, left);
    }

    /// <summary>From the box to the backpack.</summary>
    private static void Take(Chest chest, Item item)
    {
        Inventory box = chest.Box;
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
        Again(chest, left);
    }

    private static void Again(Chest chest, Item? inHand)
    {
        int snapped = Game1.activeClickableMenu?.currentlySnappedComponent?.myID ?? -1;
        Show(chest, inHand);
        if (snapped == -1 || Game1.activeClickableMenu is not { } menu)
            return;
        menu.currentlySnappedComponent = menu.getComponentWithID(snapped);
        menu.snapCursorToCurrentSnappedComponent();
    }
}
