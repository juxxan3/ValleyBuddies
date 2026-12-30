using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>What happens with a child who already walks: the first day of school, the homework, a stormy night and the first tooth.</summary>
internal sealed class LittleScene : StageRoom
{
    private static readonly Rectangle Glass = new(20, 18, 68, 58), Desk = new(200, 52, 56, 34), Quilt = new(276, 166, 204, 94);

    private readonly string _moment;
    private readonly Farmer _me;
    private readonly Little _child;
    private readonly NPC? _mate;
    private readonly Action<string> _after;
    private Rectangle _glass;
    private string _what = string.Empty, _board = string.Empty;
    private double _flashAt = -10000;
    private bool _hasTent;
    private readonly int _classes;

    /// <param name="after">What to do with it once it has been lived; it gets what is remembered of it.</param>
    internal LittleScene(string moment, Farmer me, Kid kid, NPC? mate, Action<string> after)
    {
        (_moment, _me, _child, _mate, _after) = (moment, me, kid.Look, mate, after);
        _classes = kid.Own == null ? 0 : SchoolBook.Of(kid.Own).Classes;
        Tokens = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["childName"] = kid.Name, ["title"] = kid.TitleOf(me), ["playerName"] = me.Name, ["npcName"] = mate?.displayName ?? string.Empty
        };
        SeeValley();
        Open();
    }

    protected override IEnumerable<Beat> Tale() => _moment switch
    {
        ChildAlbum.School => School(),
        ChildAlbum.Storm => Storm(),
        ChildAlbum.Tooth => Tooth(),
        ChildAlbum.Friends => Friends(),
        ChildAlbum.Essay => Essay(),
        ChildAlbum.Diploma => LastDay(),
        _ => Homework()
    };

    protected override void Told() => _after(_what);

    protected override void Beyond(SpriteBatch b)
    {
        if (_glass != Rectangle.Empty)
            DrawValley(b, _glass, _glass.X - 40f, _glass.X - 60f, _glass.Bottom + 6f, (float)Age);
    }

    protected override void InFront(SpriteBatch b)
    {
        if (_board.Length > 0)
            Words(_board, 108).Draw(b, Spot(171f, 46f), new Color(244, 246, 236));
        // the light of a lightning comes slowly and goes slowly: it never blinks
        if (Age - _flashAt is >= 0 and < 1100 and var since)
            Fill(b, -80f, -40f, 480f, 260f, new Color(214, 224, 255) * (0.42f * MathF.Sin((float)since / 1100f * MathF.PI)));
    }

    private static string T(string key, object? tokens = null) => tokens == null ? I18n.Get("grown_child.scene.little." + key) : I18n.Get("grown_child.scene.little." + key, tokens);

    private Card Pick(string key, string? item = null, string? drawing = null) => new(T(key, Tokens), item == null ? null : ItemRegistry.Create(item), drawing);

    private Beat Tells(string key) => Text("little." + key);

    private Beat Says(Body who, string key, CloudMood mood = CloudMood.Day) => Say(who, "little." + key, mood);

    // ------------------------------------------------------------------ the first day of school
    private IEnumerable<Beat> School()
    {
        Go("stage_house");
        _glass = Glass;
        Body child = Put(_child, 146f, 1), me = Put(_me, 190f, 3);
        if (_mate != null)
            Put(_mate, 222f, 3);
        yield return Tells("school.waits");
        yield return Says(child, "school.bag", CloudMood.Sunny);
        yield return Ask(Pick("school.cookie", "(O)223"), Pick("school.drawing", drawing: "home"), Pick("school.toy", "(O)103"));
        _what = new[] { "cookie", "drawing", "toy" }[Answer];
        string bag = _what;
        yield return Says(child, "school.ready", CloudMood.Shiny);

        yield return Dim(() =>
        {
            Go("stage_school");
            _glass = Glass;
        });
        NPC? penny = Game1.getCharacterFromName("Penny"), vincent = Game1.getCharacterFromName("Vincent"), jas = Game1.getCharacterFromName("Jas");
        Body? teacher = penny == null ? null : Put(penny, 214f, 3, 126f), boy = vincent == null ? null : Put(vincent, 116f, 1, 148f), girl = jas == null ? null : Put(jas, 176f, 1, 152f);
        foreach (float x in new[] { 132f, 192f })
            Put("stage_bits", Desk, x, 166f);
        (child, me) = (Put(_child, -14f, 1, 140f), Put(_me, -40f, 1, 140f));
        Walk(child, 72f, 15);
        Walk(me, 40f, 15);
        yield return Arrive();
        if (teacher != null)
            yield return Says(teacher, "school.penny", CloudMood.Sunny);
        Body friend = (bag == "drawing" ? girl ?? boy : boy ?? girl) ?? child;
        if (friend != child)
        {
            yield return Says(child, "school.hello." + bag);
            Hop(friend);
            yield return Says(friend, "school.friend." + bag, CloudMood.Love);
        }
        Quiz quiz = Quiz.Some(1, Utility.CreateDaySaveRandom(77)).FirstOrDefault() ?? new Quiz("?", new[] { ("?", (Item?)null) }, 0);
        _board = quiz.Question;
        Tokens["question"] = quiz.Question;
        Tokens["answer"] = quiz.Answers[quiz.Right].Words;
        if (teacher != null)
            yield return Says(teacher, "school.asks");
        child.Facing = 3;
        yield return Says(child, "school.help", CloudMood.Breeze);
        yield return Ask(quiz.Answers.Select(static answer => new Card(answer.Words, answer.Item)).ToArray());
        bool isRight = Answer == quiz.Right;
        child.Facing = 1;
        Hop(child);
        if (teacher != null)
            yield return Says(teacher, isRight ? "school.right" : "school.wrong", isRight ? CloudMood.Shiny : CloudMood.Day);
        if (isRight)
            Hearts(child);
        yield return Says(child, "school.bye", CloudMood.Love);
        _board = string.Empty;
        yield return Tells("school.end");
    }

    /// <summary>The class as it is on any day: Penny in front and the others at their desks.</summary>
    private (Body Penny, Body Vincent, Body Jas, Body Child, Body Me) InClass(float childAt = 72f, float meAt = -20f)
    {
        Go("stage_school");
        _glass = Glass;
        Body penny = Put(Game1.getCharacterFromName("Penny"), 214f, 3, 126f), vincent = Put(Game1.getCharacterFromName("Vincent"), 116f, 1, 148f), jas = Put(Game1.getCharacterFromName("Jas"), 176f, 1, 152f);
        foreach (float x in new[] { 132f, 192f })
            Put("stage_bits", Desk, x, 166f);
        return (penny, vincent, jas, Put(_child, childAt, 1, 140f), Put(_me, meAt, 1, 140f));
    }

    private static bool IsClassWhole => Game1.getCharacterFromName("Penny") != null && Game1.getCharacterFromName("Vincent") != null && Game1.getCharacterFromName("Jas") != null;

    // ------------------------------------------------------------------ a quarrel with Vincent
    private IEnumerable<Beat> Friends()
    {
        Go("stage_house");
        _glass = Glass;
        Body child = Put(_child, 136f, 3), me = Put(_me, 226f, 3);
        yield return Tells("friends.waits");
        Walk(me, 172f);
        yield return Arrive();
        yield return Says(child, "friends.child", CloudMood.Rain);
        yield return Ask(Pick("friends.see", drawing: "home"), Pick("friends.listen"), Pick("friends.side"));
        string first = new[] { "see", "listen", "side" }[Answer];
        child.Facing = 1;
        yield return Says(child, "friends." + first + ".child", CloudMood.Breeze);
        yield return Says(child, "friends.sorry", CloudMood.Rain);
        yield return Ask(Pick("friends.do.talk"), Pick("friends.do.draw", drawing: "friends"), Pick("friends.do.cookie", "(O)223"));
        _what = new[] { "talk", "draw", "cookie" }[Answer];
        yield return Says(child, "friends.ready", CloudMood.Sunny);
        if (!IsClassWhole)
            yield break;
        yield return Dim(() => (_, _, _, child, me) = InClass(-14f, -60f));
        yield return Tells("friends.later");
        Body vincent = People.First(static one => one.Who?.Name == "Vincent"), jas = People.First(static one => one.Who?.Name == "Jas");
        Walk(child, 82f, 15);
        yield return Arrive();
        yield return Says(child, "friends." + _what + ".gives");
        vincent.Facing = 3;
        yield return Says(vincent, "friends." + _what + ".vincent", CloudMood.Shiny);
        Hop(vincent);
        Hop(child);
        yield return Says(vincent, "friends.vincent.sorry", CloudMood.Love);
        yield return Says(jas, "friends.jas", CloudMood.Sunny);
        yield return Tells("friends.end");
    }

    // ------------------------------------------------------------------ what they wrote
    private IEnumerable<Beat> Essay()
    {
        if (!IsClassWhole)
            yield break;
        (Body penny, Body vincent, Body jas, Body child, Body me) = InClass();
        Farm farm = Game1.getFarm();
        int animals = farm.getAllFarmAnimals().Count, crops = farm.terrainFeatures.Values.Count(static ground => ground is StardewValley.TerrainFeatures.HoeDirt { crop: not null });
        (Tokens["animals"], Tokens["crops"]) = (animals, crops);
        Walk(me, 34f, 13);
        yield return Arrive();
        yield return Says(penny, "essay.penny", CloudMood.Sunny);
        yield return Says(penny, "essay.others");
        yield return Says(penny, "essay.yours", CloudMood.Love);
        child.Facing = 3;
        Thing paper = Put((b, foot, _) => Crayons.Draw(b, "essay", foot - new Vector2(0f, 9f * Px), 0.75f * Px), child.X + 15f, 126f, 24f, 20f);
        paper.Depth = 300f;
        yield return Says(child, "essay.first", CloudMood.Breeze);
        yield return Says(child, animals >= 3 ? "essay.animals" : crops >= 10 ? "essay.crops" : "essay.farm", CloudMood.Sunny);
        yield return Says(child, "essay.last", CloudMood.Love);
        Hearts(child);
        yield return Ask(Pick("essay.hug", drawing: "hug"), Pick("essay.proud"), Pick("essay.quiet"));
        _what = new[] { "hug", "proud", "quiet" }[Answer];
        paper.IsHidden = true;
        if (_what == "hug")
        {
            Walk(me, 56f, 8);
            yield return Arrive();
            Hearts(me);
        }
        yield return Says(child, "essay." + _what + ".child", CloudMood.Love);
        yield return Says(vincent, "essay.vincent");
        vincent.Facing = 1;
        yield return Says(jas, "essay.jas", CloudMood.Sunny);
        yield return Says(penny, "essay.keep", CloudMood.Shiny);
        yield return Tells("essay.end");
    }

    // ------------------------------------------------------------------ the last day of school
    private IEnumerable<Beat> LastDay()
    {
        if (!IsClassWhole)
            yield break;
        (Body penny, Body vincent, Body jas, Body child, Body me) = InClass();
        Tokens["classes"] = _classes;
        Walk(me, 34f, 13);
        yield return Arrive();
        yield return Says(penny, "diploma.penny", CloudMood.Sunny);
        vincent.Facing = 3;
        yield return Says(vincent, "diploma.vincent", CloudMood.Rain);
        jas.Facing = 3;
        yield return Says(jas, "diploma.jas");
        yield return Says(child, "diploma.child", CloudMood.Sunny);
        yield return Says(penny, "diploma.first", CloudMood.Breeze);
        yield return Ask(Pick("diploma.thanks"), Pick("diploma.fast"), Pick("diploma.party", "(O)221"));
        _what = new[] { "thanks", "fast", "party" }[Answer];
        yield return Says(_what == "party" ? vincent : penny, "diploma." + _what + ".reply", CloudMood.Love);
        Walk(child, 90f, 12);
        yield return Arrive();
        child.Facing = 2;
        Thing paper = Put((b, foot, _) => Crayons.Draw(b, "diploma", foot - new Vector2(0f, 9f * Px), 0.75f * Px), child.X, 137f, 24f, 20f);
        paper.Depth = 300f;
        Game1.playSound("newArtifact");
        Bell();
        foreach (float x in new[] { 60f, 130f, 200f, 270f })
            Burst(Spot(x, 40f), CloudBit.Petal, 12, 60f, new[] { new Color(250, 120, 130), new Color(250, 214, 110), new Color(130, 190, 250) }[(int)x % 3], 1700);
        foreach (Body who in People)
            Hop(who);
        yield return Says(penny, "diploma.gives", CloudMood.Shiny);
        yield return Says(child, "diploma.hang", CloudMood.Love);
        yield return Tells("diploma.end");
    }

    // ------------------------------------------------------------------ homework
    private IEnumerable<Beat> Homework()
    {
        Go("stage_house");
        _glass = Glass;
        Body child = Put(_child, 150f, 2, 134f), me = Put(_me, 196f, 3);
        Put("stage_bits", Desk, 150f, 160f).Size = 1.1f;
        yield return Tells("homework.waits");
        yield return Says(child, "homework.help");
        int right = 0;
        List<Quiz> all = Quiz.Some(3, Utility.CreateDaySaveRandom(_child.Name.Length, 131));
        for (int i = 0; i < all.Count; i++)
        {
            Quiz quiz = all[i];
            (Tokens["question"], Tokens["answer"], Tokens["n"]) = (quiz.Question, quiz.Answers[quiz.Right].Words, i + 1);
            yield return Says(child, "homework.asks");
            yield return Ask(quiz.Answers.Select(static answer => new Card(answer.Words, answer.Item)).ToArray());
            if (Answer == quiz.Right)
            {
                right++;
                Burst(Spot(child.X, 92f), CloudBit.Star, 8, 24f, new Color(255, 214, 100));
                Game1.playSound("reward");
                yield return Says(child, "homework.right.v" + (i + 1), CloudMood.Shiny);
            }
            else
            {
                yield return Says(child, "homework.wrong", CloudMood.Breeze);
            }
        }
        (Tokens["right"], Tokens["many"]) = (right, all.Count);
        _what = $"{right}.{all.Count}";
        yield return Says(child, right == all.Count ? "homework.all" : right > 0 ? "homework.some" : "homework.none", CloudMood.Love);
        yield return Tells("homework.end");
        _ = me;
    }

    // ------------------------------------------------------------------ a stormy night
    private (Body Child, Body Me) InTheirRoom(bool isAwake, float meAt = 170f)
    {
        Go("nursery");
        _glass = Rectangle.Empty;
        Body child = Put(_child, 286f, 2, 160f);
        child.Depth = 150f;
        Thing quilt = Put("nursery_quilt", Quilt, 298f, 220f);
        quilt.Depth = 170f;
        Body me = Put(_me, meAt, 1, 172f);
        me.Depth = 172f;
        Air = new Color(18, 20, 70) * (isAwake ? 0.16f : 0.34f);
        return (child, me);
    }

    private Beat Thunder(double wait)
    {
        _flashAt = Age;
        DelayedAction.playSoundAfterDelay("thunder_small", (int)wait);
        return Wait(wait + 700);
    }

    private IEnumerable<Beat> Storm()
    {
        (Body child, Body me) = InTheirRoom(isAwake: true, -18f);
        yield return Thunder(500);
        yield return Tells("storm.waits");
        Walk(me, 176f);
        yield return Arrive();
        yield return Says(child, "storm.child", CloudMood.Storm);
        yield return Ask(Pick("storm.count"), Pick("storm.tent"), Pick("storm.sing"));
        _what = new[] { "count", "tent", "sing" }[Answer];
        switch (_what)
        {
            case "count":
                yield return Says(me, "storm.count.me");
                yield return Thunder(1700);
                yield return Says(child, "storm.count.first");
                yield return Thunder(3200);
                yield return Says(child, "storm.count.second", CloudMood.Sunny);
                break;
            case "tent":
                yield return Says(me, "storm.tent.me", CloudMood.Shiny);
                _hasTent = true;
                Thing tent = Put(PaintTent, 268f, 174f, 116f, 84f);
                tent.Depth = 180f;
                child.Depth = 182f;
                child.Foot = 168f;
                Walk(me, 240f);
                me.Depth = 183f;
                yield return Arrive();
                yield return Thunder(900);
                yield return Says(child, "storm.tent.child", CloudMood.Love);
                break;
            default:
                yield return Says(me, "storm.sing.me", CloudMood.Music);
                Game1.playSound(SkyTuneCue);
                Burst(Spot(me.X, 110f), CloudBit.Note, 7, 30f);
                yield return Thunder(1100);
                Hop(child);
                yield return Says(child, "storm.sing.child", CloudMood.Sunny);
                break;
        }
        yield return Tells("storm.end");
    }

    private static string SkyTuneCue => Sky.SkyTune.StarCue;

    /// <summary>The blanket held up like a tent, with a little lamp inside.</summary>
    private void PaintTent(SpriteBatch b, Vector2 foot, float size)
    {
        if (!_hasTent)
            return;
        Color[] cloth = { new(226, 116, 126), new(250, 236, 214), new(116, 170, 214), new(250, 236, 214) };
        for (int row = 0; row < 80; row++)
        {
            float wide = 8f + row * 1.32f;
            for (int k = 0; k < 8; k++)
            {
                float left = -wide / 2f + k * wide / 8f;
                Color tone = cloth[k % 4];
                // the opening, where the light comes out
                bool isOpen = row > 22 && Math.Abs(left + wide / 16f) < (row - 22) * 0.52f;
                Color shade = isOpen ? Color.Lerp(new Color(255, 226, 150), new Color(236, 170, 96), row / 80f) : Color.Lerp(tone, new Color(60, 50, 110), 0.18f + 0.22f * Math.Abs(k - 3.5f) / 3.5f);
                b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X + left * Px), (int)(foot.Y - (80 - row) * Px), (int)Math.Ceiling(wide / 8f * Px) + 1, Px), shade);
            }
        }
    }

    // ------------------------------------------------------------------ the first tooth
    private IEnumerable<Beat> Tooth()
    {
        Go("stage_house");
        _glass = Glass;
        Body child = Put(_child, 146f, 1), me = Put(_me, 190f, 3);
        yield return Tells("tooth.waits");
        yield return Says(child, "tooth.child", CloudMood.Shiny);
        yield return Says(me, "tooth.me");
        yield return Says(child, "tooth.sure", CloudMood.Sunny);

        yield return Dim(() => (child, me) = InTheirRoom(isAwake: false, -18f));
        yield return Tells("tooth.night");
        yield return Ask(Pick("tooth.coin", "(O)GoldCoin"), Pick("tooth.shell", "(O)392"), Pick("tooth.note", drawing: "home"));
        _what = new[] { "coin", "shell", "note" }[Answer];
        // on tiptoe
        for (int i = 1; i <= 3; i++)
        {
            Walk(me, -18f + i * 76f, 26);
            yield return Arrive();
            Burst(Spot(child.X, 118f), CloudBit.ZSmall, 2, 12f);
            Game1.playSound("sandyStep");
            yield return Wait(260);
        }
        Thing pillow = Put(static (_, _, _) => { }, 288f, 152f, 50f, 34f);
        yield return Touch(pillow);
        Game1.playSound("shwip");
        Burst(Spot(270f, 140f), CloudBit.Sparkle, 8, 22f);
        yield return Wait(900);

        yield return Dim(() =>
        {
            Go("stage_house");
            _glass = Glass;
            (child, me) = (Put(_child, 146f, 1), Put(_me, 190f, 3));
            if (_mate != null)
                Put(_mate, 222f, 3);
        });
        Hop(child);
        yield return Says(child, "tooth.morning." + _what, CloudMood.Love);
        yield return Tells("tooth.end");
    }
}
