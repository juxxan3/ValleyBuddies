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
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>What happens in the life of a child who already has a home: love, the family that grows, and their own shop.</summary>
internal sealed partial class LifeScene : StageRoom
{
    private static readonly Rectangle Table = new(0, 0, 150, 50), Bench = new(0, 52, 190, 52), Ribbon = new(0, 106, 150, 18), RibbonLeft = new(0, 126, 74, 18), RibbonRight = new(76, 126, 74, 18),
        Coin = new(152, 0, 28, 28), Boat = new(182, 0, 40, 30), Cow = new(224, 0, 40, 30), Candle = new(270, 90, 20, 26);

    private static readonly Rectangle HomeGlass = new(20, 18, 68, 58), ShopGlass = new(21, 24, 32, 44);

    private readonly string _moment;
    private readonly Farmer _me;
    private readonly GrownChildProfile _profile;
    private readonly NPC _child;
    private readonly NPC? _partner, _mate;
    private readonly ChildAlbum _album;

    /// <summary>What is written in the album about it.</summary>
    private string _what = string.Empty;

    /// <summary>What it leaves behind once it has been told: friendship, a present, a name.</summary>
    private readonly List<Action> _leaves = new();
    private Rectangle _glass;

    internal LifeScene(string moment, Farmer me, GrownChildProfile profile, NPC child, NPC? partner, NPC? mate)
    {
        (_moment, _me, _profile, _child, _partner, _mate) = (moment, me, profile, child, partner, mate);
        _album = FamilyLife.AlbumOf(profile);
        Tokens = FamilyLife.TokensFor(me, profile, partner, mate);
        SeeValley();
        Open();
    }

    protected override IEnumerable<Beat> Tale() => _moment switch
    {
        ChildAlbum.Date => FirstDate(),
        ChildAlbum.Supper => FirstSupper(),
        ChildAlbum.Ring => Proposal(),
        ChildAlbum.Quarrel => Quarrel(),
        ChildAlbum.News => News(),
        ChildAlbum.Birth => Newborn(),
        ChildAlbum.Shop => OpeningDay(),
        ChildAlbum.Rain => RainyDay(),
        ChildAlbum.Market => Market(),
        _ => ShopBirthday()
    };

    protected override void Told()
    {
        foreach (Action leaves in _leaves)
            leaves();
        FamilyLife.Live(_profile, _moment, _what);
    }

    // ------------------------------------------------------------------ places
    private void AtTheirHome()
    {
        Go("stage_home");
        _glass = HomeGlass;
    }

    private void AtMyHome()
    {
        Go("stage_house");
        _glass = HomeGlass;
    }

    private void AtTheShore()
    {
        Go("stage_shore");
        _glass = Rectangle.Empty;
    }

    private void InTheShop()
    {
        Go("stage_shop");
        _glass = ShopGlass;
    }

    protected override void Beyond(SpriteBatch b)
    {
        if (_glass != Rectangle.Empty)
            DrawValley(b, _glass, _glass.X - 40f, _glass.X - 60f, _glass.Bottom + 6f, (float)Age);
        else if (_streetAt >= 0)
            DrawStreet(b);
    }

    // ------------------------------------------------------------------ small helpers
    private NPC Partner => _partner!;

    private static string T(string key, object? tokens = null) => tokens == null ? I18n.Get("grown_child.scene.life." + key) : I18n.Get("grown_child.scene.life." + key, tokens);

    private Card Pick(string key, string? drawing = null) => new(T(key, Tokens), null, drawing);

    private Beat Tells(string key) => Text("life." + key);

    private Beat Says(Body who, string key, CloudMood mood = CloudMood.Day, bool hops = true) => Say(who, "life." + key, mood, hops);

    private void Closer(NPC? who, int points)
    {
        if (who != null)
            _leaves.Add(() =>
            {
                if (!_me.friendshipData.ContainsKey(who.Name))
                    _me.friendshipData.Add(who.Name, new Friendship(0));
                _me.changeFriendship(points, who);
            });
    }

    /// <summary>What they think of it: "love", "like", "fine" or "bad".</summary>
    private static string TasteOf(NPC who, Item item)
    {
        try
        {
            return who.getGiftTasteForThisItem(item) switch { NPC.gift_taste_love => "love", NPC.gift_taste_like => "like", NPC.gift_taste_dislike or NPC.gift_taste_hate => "bad", _ => "fine" };
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Family] The tastes of {who.Name} could not be read: {ex.Message}", LogLevel.Trace);
            return "fine";
        }
    }

    /// <summary>From what they love, zero, to what they would rather not get, three.</summary>
    internal static int RankOf(NPC who, Item item) => TasteOf(who, item) switch { "love" => 0, "like" => 1, "bad" => 3, _ => 2 };

    private static int Dice(int many, int salt) => Utility.CreateDaySaveRandom(salt, 7717).Next(many);

    /// <summary>Something for every taste: what they love, what they like and what they would rather not get, in no order.</summary>
    private static List<Item> Choices(NPC forWhom, string[] ids, int many, int salt)
    {
        Random dice = Utility.CreateDaySaveRandom(salt, 331);
        List<(Item Item, string Taste)> all = ids.OrderBy(_ => dice.Next()).Select(static id => ItemRegistry.Create("(O)" + id)).Select(item => (item, TasteOf(forWhom, item))).ToList();
        var picked = new List<(Item Item, string Taste)>();
        foreach (string taste in new[] { "love", "bad", "like", "fine" })
        {
            if (picked.Count < many && all.FirstOrDefault(each => each.Taste == taste) is { Item: not null } one)
                picked.Add(one);
        }
        foreach (var one in all)
        {
            if (picked.Count < many && !picked.Contains(one))
                picked.Add(one);
        }
        return picked.OrderBy(_ => dice.Next()).Select(static one => one.Item).ToList();
    }

    /// <summary>Neighbours that the player already knows, for whoever comes to look.</summary>
    private List<NPC> Neighbours(int many, params string[] first)
    {
        string[] others = { "Lewis", "Evelyn", "Gus", "Robin", "Marnie", "Caroline", "Jodi", "Willy", "Pam", "George", "Demetrius", "Linus", "Pierre", "Vincent", "Jas" };
        Random dice = Utility.CreateDaySaveRandom(_profile.TotalGoldEarned, 97);
        return first.Concat(others.OrderBy(_ => dice.Next())).Distinct().Where(name => name != _partner?.Name && name != _mate?.Name)
            .Select(static name => Game1.getCharacterFromName(name)).Where(static who => who?.Sprite?.Texture != null).Take(many).ToList();
    }
}
