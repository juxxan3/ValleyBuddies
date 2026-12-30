using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>Their own shop: the day it opens, a day when nobody comes in, and its first birthday.</summary>
internal sealed partial class LifeScene
{
    private string? _sign;
    private string _chalk = string.Empty;

    /// <summary>Where nothing can be built, the shop is a room of the house: there is no front, and its name is on the blackboard.</summary>
    private bool _isRoom;

    protected override void InFront(SpriteBatch b)
    {
        string chalk = _isRoom ? _sign ?? string.Empty : _chalk;
        if (chalk.Length > 0)
            Words(chalk, 50).Draw(b, Spot(276f, 39f), new Color(244, 246, 236));
        DrawTag(b);
    }

    /// <summary>What they sell, on the shelf of the window; and the name of the shop on its board.</summary>
    private void Dress(string? name)
    {
        _sign = name;
        List<Item> goods = Goods.Of(_profile, _isRoom ? 6 : 5);
        if (_isRoom)
        {
            Arrange(goods);
            return;
        }
        for (int i = 0; i < goods.Count && i < 3; i++)
        {
            Thing one = Put(goods[i], Pane.X + (i - 1) * 18f, Pane.Y);
            one.Depth = 1f;
        }
        Thing board = Put((b, foot, size) =>
        {
            if (!string.IsNullOrEmpty(_sign))
                DrawLarge(b, _sign, foot - new Vector2(0f, 9f * Px), 8f, 100, 14, new Color(84, 36, 22), new Color(255, 226, 160));
        }, Board.X, Board.Y, 100f, 18f);
        board.Depth = 2f;
    }

    /// <summary>On the boards of the shelf, inside.</summary>
    private void Arrange(List<Item> goods)
    {
        for (int i = 0; i < goods.Count; i++)
            Put(goods[i], 112f + i % 3 * 19f + (i % 3 > 1 ? 14f : 0f), 34f + i / 3 * 28f, 1.1f).Depth = 1f;
    }

    private IEnumerable<Beat> OpeningDay()
    {
        _isRoom = !ShopHouse.HasLand(_profile);
        if (_isRoom)
            InTheShop();
        else
            AtTheStreet();
        bool hasName = !string.IsNullOrWhiteSpace(_profile.BranchCustomName);
        Dress(Written ?? (hasName ? _profile.BranchCustomName : null));
        List<NPC> neighbours = Neighbours(4, "Lewis", "Evelyn");
        float[] places = { 44f, 14f, 268f, 298f };
        var crowd = neighbours.Select((who, i) => Put(who, places[i], i < 2 ? 1 : 3, 146f)).ToList();
        Body child = Put(_child, 203f, 2, 133f), me = Put(_me, 120f, 1, 146f);
        if (_partner != null)
            Put(_partner, 236f, 3, 134f);
        if (_mate != null)
            Put(_mate, 88f, 1, 146f);
        Thing ribbon = Put("stage_bits", Ribbon, 203f, 119f);
        (ribbon.Depth, ribbon.Size) = (140f, 0.62f);
        if (Written == null)
        {
            yield return Tells(_isRoom ? "shop.waits.room" : "shop.waits");
            yield return Below();
            if (crowd.Count > 0 && crowd[0].Who!.Name == "Lewis")
            {
                yield return Says(crowd[0], "shop.mayor", CloudMood.Sunny);
                yield return Says(child, "shop.short");
            }
            if (!hasName)
            {
                string career = _profile.IsFisher ? "fisher" : _profile.IsRancher ? "rancher" : "farmer";
                string[] names = { T($"shop.name.{career}.a", Tokens), T($"shop.name.{career}.b", Tokens), T("shop.name.c", Tokens) };
                yield return Says(child, "shop.name");
                yield return Ask(names.Select(static name => new Card(name)).Append(Pick("birth.other")).ToArray());
                if (Answer == names.Length)
                {
                    EndOnce();
                    Leave(() => DevicePieces.AskName(Name, T("shop.write"), names[0]));
                    yield return Wait(100000);
                }
                _sign = names[Answer];
            }
        }
        else
        {
            (_sign, Written) = (Written, null);
        }
        Tokens["shop"] = _sign ?? string.Empty;
        if (!hasName)
        {
            string name = _sign!;
            _leaves.Add(() => FamilyLife.NameShop(_profile, name));
            Game1.playSound("hammer");
            yield return Wait(500);
        }
        yield return Says(child, "shop.cut", CloudMood.Love);
        yield return Ask(Pick("shop.cut.me"), Pick("shop.cut.both"), Pick("shop.cut.child"));
        _what = new[] { "me", "both", "child" }[Answer];
        Body hand = _what == "child" ? child : me;
        if (hand == me)
        {
            Walk(me, _what == "both" ? 180f : 188f);
            yield return Arrive();
        }
        yield return Touch(ribbon);
        ribbon.IsHidden = true;
        Game1.playSound("scissors");
        Thing left = Put("stage_bits", RibbonLeft, 178f, 129f), right = Put("stage_bits", RibbonRight, 228f, 129f);
        (left.Size, right.Size, left.Depth, right.Depth) = (0.62f, 0.62f, 140f, 140f);
        Bell();
        foreach (float x in new[] { 60f, 130f, 203f, 270f })
            Burst(Spot(x, 40f), CloudBit.Petal, 14, 60f, new[] { new Color(250, 120, 130), new Color(250, 214, 110), new Color(130, 190, 250) }[(int)x % 3], 1700);
        foreach (Body who in crowd)
            Hop(who, null);
        yield return Wait(1400);
        (left.IsHidden, right.IsHidden) = (true, true);

        Item first = Goods.Of(_profile, 5)[0];
        Tokens["item"] = first.DisplayName;
        if (crowd.Count > 1)
        {
            if (me.X > 130f)
                Walk(me, 120f);
            (crowd[1].Foot, crowd[1].Depth) = (150f, 150f);
            Walk(crowd[1], 166f);
            yield return Arrive();
            yield return Says(crowd[1], "shop.first", CloudMood.Sunny);
            Game1.playSound("purchaseClick");
        }
        yield return Says(child, "shop.coin", CloudMood.Shiny);
        Thing coin = Put("stage_bits", Coin, 98f, 104f, isHidden: true);
        (coin.Size, coin.Depth) = (2f, 400f);
        Show(coin, "newArtifact");
        yield return Wait(900);
        yield return Says(child, "shop.keep", CloudMood.Love);
        coin.IsHidden = true;
        yield return Tells("shop.end");
        _leaves.Add(() => ToTheBag(FamilyKeepsakes.Coin(_profile, _me)));
        Closer(_child, 80);
    }

    private IEnumerable<Beat> RainyDay()
    {
        InTheShop();
        Air = new Color(20, 26, 70) * 0.26f;
        Thing counter = Put("stage_bits", Bench, 210f, 160f);
        Arrange(Goods.Of(_profile, 6));
        Body child = Put(_child, 210f, 3, 136f), me = Put(_me, -16f, 1, 150f);
        me.Depth = 170f;
        yield return Tells("rain.waits");
        Game1.playSound("doorOpen");
        Walk(me, 84f);
        yield return Arrive();
        yield return Says(child, "rain.child", CloudMood.Rain);
        string written = string.Empty;
        yield return Ask(Pick("rain.soup"), Pick("rain.board"), Pick("rain.call"));
        _what = new[] { "soup", "board", "call" }[Answer];
        if (_what == "board")
        {
            yield return Says(child, "rain.write", CloudMood.Sunny);
            yield return Ask(Pick("rain.board.a"), Pick("rain.board.b"), Pick("rain.board.c"));
            Game1.playSound("shwip");
            written = new[] { ".a", ".b", ".c" }[Answer];
            _chalk = T("rain.board" + written, Tokens);
            yield return Wait(1500);
        }
        else if (_what == "soup")
        {
            Thing soup = Put(ItemRegistry.Create("(O)199"), 170f, 116f, 1.6f, isHidden: true);
            soup.Depth = 171f;
            Show(soup, "bubbles");
            yield return Says(child, "rain.soup.child", CloudMood.Yummy);
        }
        else
        {
            Walk(me, -20f, 8);
            Game1.playSound("doorClose");
            yield return Arrive();
            yield return Says(child, "rain.call.child", CloudMood.Sunny);
        }
        List<NPC> neighbours = Neighbours(3, "Pam", "Gus");
        var crowd = new List<Body>();
        for (int i = 0; i < neighbours.Count; i++)
        {
            Game1.playSound("doorOpen");
            Body who = Put(neighbours[i], -18f, 1, 150f + i * 3f);
            who.Depth = 172f + i;
            crowd.Add(who);
            Walk(who, 118f - i * 32f, 9);
            if (i == 0 && _what != "call")
                Walk(me, 24f);
            yield return Wait(700);
        }
        if (_what == "call")
            Walk(me, 20f, 9);
        yield return Arrive();
        me.Facing = 1;
        if (crowd.Count > 0)
            yield return Says(crowd[0], $"rain.{_what}.first", CloudMood.Sunny);
        if (crowd.Count > 1)
            yield return Says(crowd[1], $"rain.{_what}.second", CloudMood.Day);
        for (int i = 0; i < 3; i++)
        {
            Game1.playSound("purchaseClick");
            Burst(Spot(210f, 108f), CloudBit.Star, 5, 20f);
            Hop(child, null);
            yield return Wait(420);
        }
        yield return Says(child, "rain.more", CloudMood.Sunny);
        yield return Tells("rain.end");
        _what += written;                           // the board of the shop still says it
        Closer(_child, 60);
        _leaves.Add(() => FamilyLife.Earn(_profile, 600));
    }

    private IEnumerable<Beat> ShopBirthday()
    {
        _isRoom = ShopHouse.Of(_profile) == null && !ShopHouse.HasLand(_profile);
        if (_isRoom)
            InTheShop();
        else
            AtTheStreet();
        Dress(FamilyLife.ShopName(_profile));
        Body child = Put(_child, 180f, 2, 140f), me = Put(_me, 336f, 3, 146f);
        List<NPC> neighbours = Neighbours(4, "Evelyn", "Robin");
        float[] places = { 40f, 74f, 250f, 284f };
        var crowd = neighbours.Select((who, i) => Put(who, places[i], 2, 142f)).ToList();
        if (_partner != null)
            Put(_partner, 212f, 2, 140f);
        if (_mate != null)
            Put(_mate, 112f, 2, 142f);
        yield return Tells("year.waits");
        yield return Below();
        Walk(me, 146f);
        yield return Arrive();
        me.Facing = 2;
        yield return Says(child, "year.photo", CloudMood.Sunny);
        yield return Ask(Pick("year.smile"), Pick("year.face"), Pick("year.jump"));
        _what = new[] { "smile", "face", "jump" }[Answer];
        if (_what == "jump")
        {
            foreach (Body who in People)
                Hop(who, null);
        }
        Game1.playSound("cameraNoise");
        Burst(Spot(160f, 90f), CloudBit.Star, 10, 70f);
        yield return Wait(800);
        yield return Says(child, "year." + _what + ".child", CloudMood.Sunny);
        Item present = Goods.Named(_profile, _me);
        Tokens["item"] = present.DisplayName;
        Thing shown = Put(present, 180f, 74f, 1.8f, isHidden: true);
        shown.Depth = 300f;
        Show(shown, "newArtifact");
        yield return Says(child, "year.present", CloudMood.Love);
        shown.IsHidden = true;
        yield return Tells("year.end");
        _leaves.Add(() => ToTheBag(present));
        Closer(_child, 80);
    }
}
