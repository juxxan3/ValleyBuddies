using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>
/// A while behind the counter: real neighbours come in, say what they are looking for, and the player gives them something from
/// the shelf. What each one likes is what they really like, and it is written down in the player's own list of gifts.
/// </summary>
internal sealed partial class LifeScene
{
    private const int Customers = 5;

    /// <param name="Kind">"self", "gift", "cheap" or "best".</param>
    private sealed record Wish(NPC Who, string Kind, NPC? For, int Gold);

    private bool _isMarket;
    private int _earned;
    private NPC? _target;

    private static int Rank(string taste) => taste switch { "love" => 0, "like" => 1, "fine" => 2, _ => 3 };

    private static Item BestFor(NPC who, List<Item> goods) => goods.OrderBy(item => Rank(TasteOf(who, item))).ThenByDescending(PriceOf).First();

    private static int PriceOf(Item item) => Math.Max(5, item.sellToStorePrice());

    /// <summary>
    /// What is on the shelf today and who comes in. The shelf is chosen so that several neighbours have one thing on it that they
    /// like more than the rest: the answer is never "anything will do".
    /// </summary>
    private (List<Item> Shelf, List<Wish> Wishes) Prepare()
    {
        Random dice = Utility.CreateDaySaveRandom(_profile.SlotIndex + 3, 419);
        List<Item> all = Goods.Of(_profile, 40);
        List<NPC> known = Neighbours(30);
        int[][] ranks = known.Select(who => all.Select(item => Rank(TasteOf(who, item))).ToArray()).ToArray();
        int[] shelf = Enumerable.Range(0, Math.Min(6, all.Count)).ToArray();
        int best = -1;
        for (int turn = 0; turn < 60; turn++)
        {
            int[] some = Enumerable.Range(0, all.Count).OrderBy(_ => dice.Next()).Take(6).ToArray();
            int worth = ranks.Sum(tastes => Clear(tastes, some) is { } rank ? rank == 0 ? 3 : 1 : 0);
            if (worth > best)
                (shelf, best) = (some, worth);
        }
        List<NPC> clear = known.Where((_, i) => Clear(ranks[i], shelf) != null).OrderBy(who => Clear(ranks[known.IndexOf(who)], shelf)).ThenBy(_ => dice.Next()).Take(4).OrderBy(_ => dice.Next()).ToList();
        List<Item> goods = shelf.Select(i => all[i]).ToList();
        var wishes = new List<Wish>();
        var came = new HashSet<string>();
        foreach (NPC target in clear)
        {
            // half of them come for themselves, and the other half are looking for a present for somebody else
            NPC? friend = wishes.Count % 2 == 1 ? known.Where(who => who != target && !clear.Contains(who) && !came.Contains(who.Name)).OrderBy(_ => dice.Next()).FirstOrDefault() : null;
            wishes.Add(friend == null ? new Wish(target, "self", null, 0) : new Wish(friend, "gift", target, 0));
            came.Add((friend ?? target).Name);
        }
        foreach (NPC who in known.Where(who => !came.Contains(who.Name)).OrderBy(_ => dice.Next()).Take(Customers - wishes.Count))
            wishes.Add(wishes.Any(static wish => wish.Kind == "cheap") ? new Wish(who, "best", null, 0) : new Wish(who, "cheap", null, goods.Select(PriceOf).OrderBy(static price => price).ElementAt(1)));
        return (goods, wishes.OrderBy(_ => dice.Next()).ToList());
    }

    /// <summary>How much somebody likes the best thing of the shelf, when it is easy to tell apart from the rest.</summary>
    private static int? Clear(int[] tastes, int[] shelf)
    {
        int top = shelf.Min(i => tastes[i]);
        return top < 2 && shelf.Count(i => tastes[i] == top) <= 2 ? top : null;
    }

    private IEnumerable<Beat> Market()
    {
        InTheShop();
        (_isMarket, _what) = (true, string.Empty);
        Thing counter = Put("stage_bits", Bench, 214f, 160f);
        (List<Item> goods, List<Wish> wishes) = Prepare();
        var shelf = new List<Thing>();
        for (int i = 0; i < goods.Count; i++)
        {
            Thing one = Put(goods[i], 108f + i % 3 * 24f + (i % 3 == 2 ? 24f : i % 3 == 1 ? 4f : 0f), 33f + i / 3 * 28f, 1.3f);
            one.Depth = 1f;
            shelf.Add(one);
        }
        Body child = Put(_child, 268f, 3, 136f), me = Put(_me, 218f, 3, 136f);
        _chalk = T("market.board", Tokens);
        yield return Tells("market.waits");
        yield return Says(child, "market.how", CloudMood.Sunny);
        int right = 0, turn = 0;
        foreach (Wish wish in wishes)
        {
            Body who = Put(wish.Who, -18f, 1, 150f);
            who.Depth = 172f;
            Game1.playSound("doorOpen");
            Walk(who, 92f, 9);
            yield return Arrive();
            Tokens["other"] = wish.For?.displayName ?? string.Empty;
            Tokens["gold"] = wish.Gold;
            yield return Says(who, $"market.{wish.Kind}.v{turn++ % 2 + 1}");
            NPC? taste = _target = wish.Kind == "self" ? wish.Who : wish.For;
            yield return Touch(shelf.ToArray());
            Item given = Touched!.Item!;
            Item better = taste != null ? BestFor(taste, goods) : wish.Kind == "cheap" ? goods.Where(item => PriceOf(item) <= wish.Gold).OrderByDescending(PriceOf).First() : goods.OrderByDescending(PriceOf).First();
            _target = null;
            bool isRight = taste != null ? Rank(TasteOf(taste, given)) == Rank(TasteOf(taste, better)) : wish.Kind == "cheap" ? PriceOf(given) <= wish.Gold : PriceOf(given) >= PriceOf(better);
            (Tokens["item"], Tokens["better"]) = (given.DisplayName, better.DisplayName);
            Thing sold = Put(given, 176f, 114f, 1.5f, isHidden: true);
            sold.Depth = 171f;
            Show(sold);
            yield return Wait(450);
            if (isRight)
            {
                right++;
                Hop(who, null);
                Burst(Spot(who.X, 96f), CloudBit.Heart, 8, 26f);
                yield return Says(who, $"market.right.v{1 + Dice(3, turn)}", CloudMood.Love);
            }
            else
            {
                yield return Says(who, "market.wrong." + wish.Kind, CloudMood.Breeze);
            }
            if (wish.Kind != "cheap" || isRight)
            {
                _earned += PriceOf(given) * (isRight ? 3 : 2);
                Game1.playSound("purchaseClick");
                Burst(Spot(176f, 108f), CloudBit.Star, 5, 18f, new Color(255, 220, 110));
            }
            // what has just been found out is worth remembering
            if (taste != null)
            {
                string name = taste.Name, id = isRight ? given.ItemId : better.ItemId;
                _leaves.Add(() => _me.revealGiftTaste(name, id));
            }
            Closer(wish.Who, isRight ? 20 : 8);
            sold.IsHidden = true;
            Walk(who, -20f, 8);
            yield return Wait(650);
        }
        (Tokens["many"], Tokens["gold"], Tokens["right"]) = (turn, _earned, right);
        _what = $"{right}.{turn}";
        yield return Says(child, right >= 4 ? "market.child.great" : right >= 2 ? "market.child.good" : "market.child.first", CloudMood.Sunny);
        yield return Tells("market.end");
        Item present = goods[Dice(goods.Count, 23)].getOne();
        if (present is StardewValley.Object made)
            made.Quality = right >= 4 ? 4 : right >= 2 ? 2 : 1;
        _leaves.Add(() =>
        {
            FamilyLife.Earn(_profile, _earned);
            ToTheBag(present);
        });
        Closer(_child, 30 + right * 6);
    }

    /// <summary>The name and the price of whatever is under the hand, and what the player already knows about it.</summary>
    private void DrawTag(SpriteBatch b)
    {
        if (!_isMarket || Pointed?.Item is not { } item)
            return;
        CloudText words = Words(I18n.Get("grown_child.scene.life.market.tag", new { item = item.DisplayName, gold = PriceOf(item) }), 150);
        int wide = (int)Math.Ceiling(words.Width / Px) + 18, high = (int)Math.Ceiling(words.Height / Px) + 10;
        Rectangle tag = Box(163 - wide / 2, 92, wide, high);
        PaperSign.DrawCard(b, Px, tag);
        words.Draw(b, tag.Center.ToVector2(), PaperSign.Ink);
        if (_target is not { } target || !_me.hasGiftTasteBeenRevealed(target, item.ItemId))
            return;
        CloudBit? known = Rank(TasteOf(target, item)) switch { 0 => CloudBit.Heart, 1 => CloudBit.HeartSmall, 3 => CloudBit.Drop, _ => null };
        if (known is { } bit)
            CloudBits.Draw(b, bit, new Vector2(tag.Right, tag.Top), Color.White, 1.4f * Px);
    }
}
