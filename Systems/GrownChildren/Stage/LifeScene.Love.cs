using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>The first date, the first supper with the family, the proposal and the first quarrel.</summary>
internal sealed partial class LifeScene
{
    private static readonly string[] Presents = { "591", "595", "376", "421", "597", "66", "86", "80", "338", "220", "221", "395", "206", "340", "344", "196", "216", "428", "393", "442", "330", "167", "92", "304", "613", "634", "254", "258", "398", "303" };

    /// <summary>Answers of their own to the great question.</summary>
    private static readonly HashSet<string> WithWords = new() { "Abigail", "Alex", "Elliott", "Emily", "Haley", "Harvey", "Leah", "Maru", "Penny", "Sam", "Sebastian", "Shane" };

    private IEnumerable<Beat> FirstDate()
    {
        AtTheirHome();
        Body child = Put(_child, 150f), me = Put(_me, 214f, 3);
        yield return Tells("date.waits");
        child.Facing = 1;
        yield return Says(child, "date.hello", CloudMood.Sunny);
        List<Item> gifts = Choices(Partner, Presents, 4, _profile.SlotIndex + 5);
        yield return Says(child, "date.which");
        yield return Ask(gifts.Select(static gift => new Card(gift.DisplayName, gift)).ToArray());
        Item gift = gifts[Answer];
        string taste = TasteOf(Partner, gift);
        (_what, Tokens["item"]) = (gift.ItemId, gift.DisplayName);
        Thing held = Put(gift, child.X, child.Foot - 66f, 1.3f);
        Hop(child);
        yield return Says(child, "date.thanks", CloudMood.Love);
        yield return Ask(Pick("date.tip.self"), Pick("date.tip.ask"), Pick("date.tip.joke"));
        string tip = new[] { "self", "ask", "joke" }[Answer];
        yield return Says(child, "date.ready", CloudMood.Sunny);

        Body partner = null!;
        yield return Dim(() =>
        {
            AtTheShore();
            (Falls, FallsIn) = (CloudBit.Sparkle, new Color(255, 236, 170) * 0.5f);
            partner = Put(Partner, 196f, 3, 138f);
            child = Put(_child, -14f, 1, 138f);
            held = Put(gift, child.X, child.Foot - 66f, 1.3f);
        });
        Walk(child, 150f, 15);
        yield return Follow(held, child);
        yield return Says(partner, "date.there", CloudMood.Sunny);
        yield return Says(child, "date.gift", CloudMood.Love);
        (held.X, held.PopAt) = (partner.X, Age);
        Game1.playSound("give_gift");
        yield return Says(partner, "date.taste." + taste, taste == "love" ? CloudMood.Love : taste == "bad" ? CloudMood.Breeze : CloudMood.Sunny);
        if (taste is "love" or "like")
            Hearts(partner);
        else if (taste == "bad")
            yield return Says(child, "date.taste.bad.child", CloudMood.Sad);
        held.IsHidden = true;
        yield return Says(child, "date." + tip + ".child");
        yield return Says(partner, "date." + tip + ".partner", CloudMood.Sunny);
        if (tip == "joke")
        {
            Hop(partner);
            yield return Wait(500);
        }
        Hearts(child, 5);
        yield return Says(partner, "date.again", CloudMood.Love);
        Air = new Color(16, 14, 60) * 0.34f;
        yield return Tells("date.end");
        Closer(_child, taste == "love" ? 60 : 40);
        Closer(Partner, 30);
    }

    /// <summary>What is held goes along with whoever holds it.</summary>
    private Beat Follow(Thing held, Body who)
    {
        _held = (held, who);
        return Arrive();
    }

    private (Thing What, Body Who)? _held;

    public override void update(GameTime time)
    {
        LookDown();
        base.update(time);
        if (_held is not { } held)
            return;
        held.What.X = held.Who.X;
        if (!held.Who.IsWalking)
            _held = null;
    }

    private IEnumerable<Beat> FirstSupper()
    {
        AtMyHome();
        Air = new Color(30, 16, 70) * 0.16f;
        Thing table = Put("stage_bits", Table, 160f, 163f);
        Body me = Put(_me, 92f, 1, 136f), partner = Put(Partner, 336f, 3, 136f), child = Put(_child, 312f, 3, 136f);
        Body? mate = _mate == null ? null : Put(_mate, 124f, 1, 136f);
        Thing candle = Put("stage_bits", Candle, 160f, 128f);
        candle.Depth = 170f;
        yield return Tells("supper.waits");
        Game1.playSound("doorOpen");
        Walk(child, 196f);
        Walk(partner, 230f);
        yield return Arrive();
        yield return Says(child, "supper.hello", CloudMood.Sunny);
        yield return Says(partner, "supper.thanks", CloudMood.Day);

        string[] known = _me.cookingRecipes.Keys.Select(static name => CraftingRecipe.cookingRecipes.TryGetValue(name, out string? raw) ? raw.Split('/') : null).Where(static parts => parts is { Length: > 2 }).Select(static parts => parts![2].Split(' ')[0]).Where(static id => ItemRegistry.Exists("(O)" + id)).ToArray();
        List<Item> dishes = Choices(Partner, known.Length >= 3 ? known : known.Concat(new[] { "194", "216", "196", "210" }).Distinct().ToArray(), 3, _profile.SlotIndex + 9);
        yield return Tells("supper.dish");
        yield return Ask(dishes.Select(static dish => new Card(dish.DisplayName, dish)).ToArray());
        Item dish = dishes[Answer];
        (_what, Tokens["item"]) = (dish.ItemId, dish.DisplayName);
        foreach (float x in new[] { 104f, 136f, 186f, 216f })
        {
            Thing plate = Put(dish.getOne(), x, 127f, 1f, isHidden: true);
            plate.Depth = 171f;
            Show(plate, null);
        }
        Game1.playSound("dwop");
        string taste = TasteOf(Partner, dish);
        yield return Says(partner, "supper.taste." + taste, taste is "love" or "like" ? CloudMood.Yummy : CloudMood.Breeze);
        if (taste == "bad")
        {
            yield return Says(child, "supper.taste.bad.child", CloudMood.Sunny);
            Hop(partner);
        }

        var topics = new List<string> { "word", "how", "plans" };
        for (int turn = 0; turn < 2; turn++)
        {
            yield return Tells(turn == 0 ? "supper.talk" : "supper.more");
            yield return Ask(topics.Select(topic => Pick("supper." + topic)).ToArray());
            string about = topics[Answer];
            topics.RemoveAt(Answer);
            if (about == "word")
            {
                bool isKnown = _album.WhatOf(ChildAlbum.Word) is { Length: > 0 } word && Tokens.TryAdd("word", WordRoom.NameOf(word));
                yield return Says(me, isKnown ? "supper.word.known" : "supper.word.me");
                yield return Says(child, "supper.word.child", CloudMood.Sad);
                yield return Says(partner, "supper.word.partner", CloudMood.Love);
            }
            else if (about == "how")
            {
                yield return Says(partner, "supper.how.partner", CloudMood.Sunny);
                yield return Says(child, "supper.how.child", CloudMood.Love);
            }
            else
            {
                yield return Says(child, "supper.plans.child");
                yield return Says(partner, "supper.plans." + (_profile.IsFisher ? "fisher" : _profile.IsRancher ? "rancher" : "farmer"), CloudMood.Sunny);
            }
        }
        if (mate != null)
            yield return Says(mate, "supper.mate", CloudMood.Sunny);
        Hearts(child);
        yield return Tells("supper.end");
        Closer(Partner, taste is "love" ? 120 : 80);
        Closer(_child, 50);
    }

    private IEnumerable<Beat> Proposal()
    {
        AtTheirHome();
        Body child = Put(_child, 150f, 1), me = Put(_me, 214f, 3);
        yield return Tells("ring.waits");
        yield return Says(child, "ring.look", CloudMood.Shiny);
        Thing pendant = Put(ItemRegistry.Create("(O)460"), 182f, 104f, 1.6f, isHidden: true);
        Show(pendant, "newArtifact");
        Burst(Spot(182f, 92f), CloudBit.Sparkle, 8, 20f);
        yield return Wait(900);
        yield return Says(child, "ring.words");
        yield return Ask(Pick("ring.short"), Pick("ring.funny"), Pick("ring.memory"));
        _what = new[] { "short", "funny", "memory" }[Answer];
        yield return Says(child, "ring.try", CloudMood.Sad);
        yield return Says(me, "ring.calm", CloudMood.Love);
        yield return Says(child, "ring.go", CloudMood.Sunny);

        Body partner = null!;
        yield return Dim(() =>
        {
            AtTheShore();
            (Falls, FallsIn) = (CloudBit.Sparkle, new Color(255, 236, 170) * 0.5f);
            partner = Put(Partner, 196f, 0, 138f);
            child = Put(_child, -14f, 1, 138f);
            // from the pier everything can be seen
            me = Put(_me, 14f, 1, 77f);
        });
        Walk(child, 148f, 15);
        yield return Arrive();
        yield return Says(partner, "ring.partner", CloudMood.Sunny);
        partner.Facing = 3;
        yield return Says(child, "ring." + _what + ".words", CloudMood.Love);
        pendant = Put(ItemRegistry.Create("(O)460"), 172f, 108f, 1.4f, isHidden: true);
        Show(pendant, "newArtifact");
        yield return Says(child, "ring.question", CloudMood.Love);
        yield return Wait(1100);
        Hop(partner);
        yield return Says(partner, WithWords.Contains(Partner.Name) ? "ring.yes." + Partner.Name : "ring.yes.other", CloudMood.Love);
        Bell();
        Burst(Spot(172f, 92f), CloudBit.Heart, 16, 48f);
        Burst(Spot(172f, 60f), CloudBit.Star, 14, 60f);
        (child.X, partner.X, pendant.IsHidden) = (160f, 184f, true);
        me.IsCarrying = true;
        Hop(me);
        yield return Wait(1500);
        yield return Says(child, "ring.spy", CloudMood.Sunny);
        yield return Tells("ring.end");
        Closer(_child, 80);
        Closer(Partner, 80);
    }

    private IEnumerable<Beat> Quarrel()
    {
        AtTheirHome();
        Body child = Put(_child, 128f, 1), partner = Put(Partner, 196f, 3), me = Put(_me, 336f, 3);
        Thing boat = Put("stage_bits", Boat, 128f, 74f), cow = Put("stage_bits", Cow, 196f, 74f);
        (child.IsCarrying, partner.IsCarrying) = (true, true);
        yield return Tells("quarrel.waits");
        yield return Says(child, "quarrel.child", CloudMood.Storm);
        yield return Says(partner, "quarrel.partner", CloudMood.Storm);
        Game1.playSound("doorOpen");
        Walk(me, 250f);
        yield return Arrive();
        (child.Facing, partner.Facing) = (1, 1);
        yield return Says(child, "quarrel.you");
        yield return Ask(Pick("quarrel.boat"), Pick("quarrel.cow"), Pick("quarrel.both"));
        _what = new[] { "boat", "cow", "both" }[Answer];
        Game1.playSound("hammer");
        if (_what != "cow")
            (boat.X, boat.Foot, boat.PopAt) = (_what == "both" ? 254f : 271f, 40f, Age);
        if (_what != "boat")
            (cow.X, cow.Foot, cow.PopAt) = (_what == "both" ? 292f : 271f, 40f, Age);
        yield return Wait(800);
        if (_what == "boat")
        {
            yield return Says(partner, "quarrel.boat.partner");
            yield return Says(child, "quarrel.boat.child", CloudMood.Sad);
        }
        else if (_what == "cow")
        {
            yield return Says(child, "quarrel.cow.child");
            yield return Says(partner, "quarrel.cow.partner", CloudMood.Sunny);
        }
        else
        {
            yield return Says(partner, "quarrel.both.partner", CloudMood.Sunny);
            yield return Says(child, "quarrel.both.child", CloudMood.Love);
        }
        (boat.IsHidden, cow.IsHidden) = (_what == "cow", _what == "boat");
        Face(child, partner);
        Hearts(child, 6);
        Hearts(partner, 6);
        yield return Wait(700);
        yield return Tells("quarrel.end");
        Closer(_child, 40);
        Closer(Partner, 40);
    }
}
