using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>What is said in the shop: with whoever keeps it, with the customers, and with those who need a hand to choose a present.</summary>
internal static class ShopTalk
{
    private const int Coins = 20, Chats = 8;

    /// <summary>For whom each one looks for a present.</summary>
    private static readonly Dictionary<string, string> Friends = new(StringComparer.Ordinal)
    {
        ["Lewis"] = "Marnie", ["Evelyn"] = "George", ["Gus"] = "Pam", ["Robin"] = "Demetrius", ["Marnie"] = "Shane", ["Caroline"] = "Abigail", ["Jodi"] = "Sam", ["Willy"] = "Elliott", ["Pam"] = "Penny",
        ["Demetrius"] = "Maru", ["Linus"] = "Robin", ["Pierre"] = "Caroline", ["Clint"] = "Emily", ["Leah"] = "Robin", ["Elliott"] = "Willy", ["Harvey"] = "Maru", ["Emily"] = "Haley",
        ["Sam"] = "Sebastian", ["Penny"] = "Pam", ["Kent"] = "Jodi"
    };

    private static string T(string key, object? tokens = null) => tokens == null ? I18n.Get("shop.child." + key) : I18n.Get("shop.child." + key, tokens);

    /// <summary>The words that change: the child, their shop, who speaks and how they call the player.</summary>
    internal static Dictionary<string, object> Tokens(GrownChildProfile child, NPC? who)
    {
        NPC? partner = string.IsNullOrWhiteSpace(child.PartnerNpcId) ? null : Game1.getCharacterFromName(child.PartnerNpcId);
        Dictionary<string, object> tokens = FamilyLife.TokensFor(Game1.player, child, partner, null);
        tokens["npcName"] = who?.displayName ?? string.Empty;
        return tokens;
    }

    // ------------------------------------------------------------------ at the counter
    internal static void AtCounter(GrownChildProfile child)
    {
        Farmer me = Game1.player;
        bool isMine = child.OwnerFarmerId == me.UniqueMultiplayerID;
        NPC? keeper = ShopFolk.Keeper(child);
        ShopBook? book = ShopBook.Of(child);
        bool isReady = isMine && book is { OrderMany: > 0 } && book.OrderDay < Game1.Date.TotalDays && !ShopFolk.IsDone("picked");
        if (keeper == null)
        {
            // with nobody there, what was ordered waits on the counter with a note
            if (isReady)
                Pick(child, book!, null);
            else
                ShopShelf.Open(child);
            return;
        }
        var answers = new List<string>();
        if (keeper is not Passerby && FamilyLife.IsAsking(child))
            answers.Add("moment");
        answers.Add("buy");
        if (isReady)
            answers.Add("pick");
        else if (isMine && book is { OrderMany: 0 })
            answers.Add("order");
        if (isMine)
            answers.Add("sell");
        answers.Add("gift");
        if (isMine)
            answers.Add("news");
        answers.AddRange(new[] { "chat", "leave" });
        Dictionary<string, object> tokens = Tokens(child, keeper);
        string question = !isMine ? "ask.other" : keeper is Passerby ? "ask.partner" : "ask.v" + (1 + (Game1.Date.TotalDays + Game1.timeOfDay / 100) % 3);
        Ask(keeper, T(question, tokens), answers.Select(key => ("shop_" + key, T("answer." + key, tokens))).ToList(), key => Do(child, keeper, key));
    }

    /// <summary>The wheel of clouds, with a picture for each answer.</summary>
    internal static void Ask(NPC body, string question, List<(string Key, string Words)> answers, Action<string> then)
    {
        Game1.player.Halt();
        CloudThought.Let(body.Name);
        Game1.currentLocation.createQuestionDialogue(question, answers.Select(static each => new Response(each.Key, each.Words)).ToArray(), (_, key) => DelayedAction.functionAfterDelay(() =>
        {
            if (StardewModdingAPI.Context.IsPlayerFree)
                then(key);
        }, 120), body);
        CloudWheel.TakeOver(body, everyAnswer: true);
    }

    private static void Do(GrownChildProfile child, NPC keeper, string key)
    {
        switch (key)
        {
            case "shop_moment":
                FamilyLife.OpenAsked(child);
                break;
            case "shop_buy":
                ShopShelf.Open(child);
                break;
            case "shop_order":
                Order(child, keeper);
                break;
            case "shop_pick" when ShopBook.Of(child) is { OrderMany: > 0 } book:
                Pick(child, book, keeper);
                break;
            case "shop_sell":
                ShopChest.Open(child, isGift: false);
                break;
            case "shop_gift":
                ShopChest.Open(child, isGift: true);
                break;
            case "shop_news":
                News(child, keeper);
                break;
            case "shop_chat" when keeper is Passerby one:
                With(one);
                break;
            case "shop_chat":
                Say(keeper, T("chat.v" + (1 + (Game1.Date.TotalDays + child.SlotIndex * 3 + (ShopFolk.IsDone("chat") ? 1 : 0)) % Chats), Tokens(child, keeper)), 5200);
                if (ShopFolk.Do("chat") && Game1.player.friendshipData.ContainsKey(child.ChildNpcId))
                    Game1.player.changeFriendship(8, keeper);
                break;
        }
    }

    private static void Say(NPC who, string words, int ms)
    {
        if (who is Passerby one)
            one.Say(words, ms);
        else
            ModEntry.ConversationBridge.ShowCompanionBubble(who, words, ms);
    }

    /// <summary>How the day is going, with the true numbers.</summary>
    private static void News(GrownChildProfile child, NPC keeper)
    {
        ShopBook? book = ShopBook.Of(child);
        int today = book?.Day == Game1.Date.TotalDays ? book.Today : 0;
        Dictionary<string, object> tokens = Tokens(child, keeper);
        (tokens["today"], tokens["total"]) = (today, book?.Total ?? 0);
        (tokens["gold"], tokens["many"]) = (book?.Owed ?? 0, book?.OwedMany ?? 0);
        var lines = new List<string> { T(today == 0 ? "news.none" : today == 1 ? "news.one" : today < 5 ? "news.some" : "news.many", tokens) };
        if (book is { Owed: > 0 })
            lines.Add(T(book.OwedMany == 1 ? "news.yours.one" : "news.yours", tokens));
        if (book is { OldMany: > 0 } && book.OldDay >= Game1.Date.TotalDays - 1)
        {
            (tokens["gold"], tokens["many"]) = (book.OldGold, book.OldMany);
            if (book.OldKey.Length > 0)
                tokens["item"] = ShopStore.Find(child, book.OldKey).Item.DisplayName;
            lines.Add(T(book.OldKey.Length > 0 ? "news.old.one" : "news.old", tokens));
        }
        if (ShopWork.All(child).OrderBy(static each => each.Ready).FirstOrDefault() is { } brew)
        {
            (tokens["item"], tokens["days"]) = (brew.Item.DisplayName, brew.DaysLeft);
            lines.Add(T(brew.DaysLeft == 1 ? "news.work.tomorrow" : "news.work", tokens));
        }
        if (book is not { Owed: > 0 } && ShopShelf.Yours(child).Count == 0)
            lines.Add(T("news.box", tokens));
        if (Game1.dayOfMonth % 7 == 0)
            lines.Add(T("news.tomorrow", tokens));
        Say(keeper, lines[0], 4200);
        for (int i = 1; i < lines.Count; i++)
            ShopFolk.Later(4400 * i, keeper, lines[i], 4200);
    }

    // ------------------------------------------------------------------ something for tomorrow
    private static void Order(GrownChildProfile child, NPC keeper)
    {
        var stock = new Dictionary<ISalable, ItemStockInformation>();
        var had = new Dictionary<string, int>();
        var keys = new Dictionary<ISalable, string>();
        // everything that there is in the back of the shop, also what is not on the shelf today
        foreach (Kept kept in ShopStore.All(child).OrderByDescending(static each => each.Many))
        {
            Item pack = kept.Item.getOne();
            pack.Stack = Math.Min(kept.Many, ShopShelf.Bulk);
            keys[pack] = kept.Key;
            had[pack.QualifiedItemId] = Game1.player.Items.CountId(pack.QualifiedItemId);
            int one = Math.Max(kept.Item.sellToStorePrice() + 1, (int)(ShopShelf.PriceOf(kept.Item, false) * 0.9f));
            stock[pack] = new ItemStockInformation(one * pack.Stack, 1, stockMode: StardewValley.GameData.Shops.LimitedStockMode.None);
        }
        if (stock.Count == 0)
        {
            Game1.drawObjectDialogue(T("empty"));
            return;
        }
        ShopMenu? menu = null;
        menu = new ShopMenu("VB_ChildShopOrder", stock, 0, null, (salable, _, _, info) =>
        {
            if (salable is not Item pack || !keys.TryGetValue(salable, out string? key))
                return false;
            int many = pack.Stack;
            // it is paid now and picked up another day
            DevicePieces.DropBought(menu!);
            ShopBook.Send(child, "order", key, many, info.Price);
            ShopShelf.LookAgain();
            DelayedAction.functionAfterDelay(() =>
            {
                // the shop window of the phone may put it straight into the backpack
                int extra = Game1.player.Items.CountId(pack.QualifiedItemId) - had.GetValueOrDefault(pack.QualifiedItemId);
                if (extra > 0)
                    Game1.player.Items.ReduceId(pack.QualifiedItemId, Math.Min(extra, many));
                Say(keeper, T("order.done", new { item = pack.DisplayName, many }), 4200);
            }, 200);
            return true;
        })
        {
            portraitTexture = keeper.Portrait,
            potraitPersonDialogue = Game1.parseText(T("order.menu", Tokens(child, keeper)), Game1.dialogueFont, 304)
        };
        Game1.activeClickableMenu = menu;
    }

    private static void Pick(GrownChildProfile child, ShopBook book, NPC? keeper)
    {
        Item pack = ShopStore.Ordered(child.ChildNpcId)?.getOne() ?? ItemRegistry.Create("(O)" + book.Order);
        pack.Stack = book.OrderMany;
        if (!Game1.player.couldInventoryAcceptThisItem(pack))
        {
            Game1.drawObjectDialogue(T("order.full", new { item = pack.DisplayName, many = pack.Stack }));
            return;
        }
        if (!ShopFolk.Do("picked"))
            return;
        ShopBook.Send(child, "picked");
        Game1.player.addItemToInventory(pack);
        Game1.playSound("coin");
        if (keeper != null)
            Say(keeper, T("order.here", Tokens(child, keeper)), 3400);
        else
            Game1.drawObjectDialogue(T("order.note", new { childName = child.DisplayName, item = pack.DisplayName, many = pack.Stack }));
    }

    // ------------------------------------------------------------------ with a customer
    internal static string Helped(Passerby one) => "helped" + one.Child.ChildNpcId + one.Real.Name;

    private static NPC? FriendOf(NPC who) => Friends.TryGetValue(who.Name, out string? name) ? Game1.getCharacterFromName(name) : null;

    /// <summary>What they need help with, or nothing.</summary>
    internal static string? Need(Passerby one)
    {
        Dictionary<string, object> tokens = Tokens(one.Child, one.Real);
        tokens["gold"] = Coins;
        if (one.Visit?.Errand == Errand.IsShort)
            return T("short." + one.Real.Name, tokens);
        if (FriendOf(one.Real) is not { } friend)
            return null;
        tokens["friend"] = friend.displayName;
        return T("advice.need", tokens);
    }

    internal static void With(Passerby one)
    {
        Farmer me = Game1.player;
        if (one.Visit is { Errand: Errand.WantsAdvice or Errand.IsShort } visit && one.Leg?.Step is ShopStep.Enters or ShopStep.Looks && !ShopFolk.IsDone(Helped(one)))
        {
            if (visit.Errand == Errand.IsShort)
                AskForCoins(one);
            else if (FriendOf(one.Real) is { } friend)
                AskAdvice(one, friend);
            return;
        }
        // the talk of the day and the presents, as if they had met anywhere else
        NPC real = one.Real;
        bool hasNews = real.CurrentDialogue.Count > 0, isGift = me.ActiveObject is { } gift && gift.canBeGivenAsGift();
        if ((hasNews || isGift) && real.checkAction(me, me.currentLocation))
            return;
        int which = 1 + (Game1.Date.TotalDays + (ShopFolk.Do("folk" + real.Name) ? 0 : 1)) % 2;
        one.Say(T(one.Visit?.Errand == Errand.BringsLunch ? $"lunch.sits.v{which}" : one.Visit?.IsPartner != false ? $"helps.v{which}" : $"folk.{real.Name}.v{which}", Tokens(one.Child, real)), 4200);
    }

    /// <summary>A present for somebody: three things of the shelf, and one of them is better than the others.</summary>
    private static void AskAdvice(Passerby one, NPC friend)
    {
        Dictionary<string, object> tokens = Tokens(one.Child, one.Real);
        tokens["friend"] = friend.displayName;
        Random dice = Utility.CreateDaySaveRandom(one.Real.Name.Length, 677);
        List<Item> goods = ShopShelf.Of(one.Child).Where(static each => each.Left > 0).Select(static each => each.Item).OrderBy(_ => dice.Next()).ToList();
        if (goods.Count < 3)
            return;
        Item best = goods.OrderBy(item => LifeScene.RankOf(friend, item)).First(), worst = goods.OrderByDescending(item => LifeScene.RankOf(friend, item)).First();
        List<Item> choices = new[] { best, worst }.Concat(goods).Distinct().Take(3).OrderBy(_ => dice.Next()).ToList();
        List<(string, string)> answers = choices.Select(static item => (CloudIcons.Pick + item.QualifiedItemId, item.DisplayName)).ToList();
        answers.Add(("shop_sorry", T("advice.later", tokens)));
        Ask(one, T("advice.ask", tokens), answers, key =>
        {
            if (choices.FirstOrDefault(item => CloudIcons.Pick + item.QualifiedItemId == key) is not { } item || !ShopFolk.Do(Helped(one)))
                return;
            int rank = LifeScene.RankOf(friend, item);
            tokens["item"] = item.DisplayName;
            string how = rank <= 1 ? "good" : rank == 2 ? "fine" : "bad";
            one.Cheer(rank <= 1 ? 900 : 1);
            one.Say(T("advice." + how, tokens), 4600);
            Farmer me = Game1.player;
            if (!me.hasGiftTasteBeenRevealed(friend, item.ItemId))
            {
                me.revealGiftTaste(friend.Name, item.ItemId);
                Game1.addHUDMessage(new HUDMessage(T("advice.hud." + how, tokens), HUDMessage.newQuest_type) { timeLeft = 6000f });
            }
            Befriend(one.Real, rank <= 1 ? 25 : 12);
            if (rank <= 1)
                Befriend(friend, 12);
        });
    }

    /// <summary>A little one who wants to buy something and does not have enough money.</summary>
    private static void AskForCoins(Passerby one)
    {
        Farmer me = Game1.player;
        Dictionary<string, object> tokens = Tokens(one.Child, one.Real);
        tokens["gold"] = Coins;
        var answers = new List<(string, string)>();
        if (me.Money >= Coins)
            answers.Add(("shop_coins", T("short.give", tokens)));
        if (ShopFolk.Keeper(one.Child) != null)
            answers.Add(("shop_deal", T("short.deal", tokens)));
        answers.Add(("shop_sorry", T("short.leave", tokens)));
        Ask(one, T("short.ask", tokens), answers, key =>
        {
            if (key is not ("shop_coins" or "shop_deal") || !ShopFolk.Do(Helped(one)))
                return;
            if (key == "shop_coins")
            {
                me.Money -= Coins;
                Game1.playSound("coin");
            }
            one.Cheer();
            one.Say(T(key == "shop_coins" ? "short.thanks" : "short.dealt", tokens), 4200);
            if (key == "shop_deal" && ShopFolk.Keeper(one.Child) is { } keeper)
                ShopFolk.Later(2600, keeper, T("short.keeper", tokens), 3600);
            Befriend(one.Real, key == "shop_coins" ? 40 : 15);
        });
    }

    private static void Befriend(NPC who, int points)
    {
        if (Game1.player.friendshipData.ContainsKey(who.Name))
            Game1.player.changeFriendship(points, who);
    }
}
