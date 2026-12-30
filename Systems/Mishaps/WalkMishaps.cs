using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>Something that happens to two people who are out for a walk.</summary>
internal abstract class WalkMishap : Mishap
{
    private double _thinks;
    private List<Point>? _way;
    private int _side = 1;

    protected string PlayerName => GrownChildRegistryService.ResolveFarmerAddressName(Who, Me);

    /// <summary>Free ground around the farmer, with nothing planted or standing on it, in any order.</summary>
    protected List<Point> Ground(float least, float most) => InView().Where(tile =>
    {
        Vector2 at = tile.ToVector2();
        float far = Vector2.Distance(at, Me.Tile);
        return far >= least && far <= most && !Place.terrainFeatures.ContainsKey(at) && !Place.Objects.ContainsKey(at) && !IsBehind(tile);
    }).ToList();

    /// <summary>Whether a roof or the top of a tree of the map is drawn over that tile.</summary>
    private bool IsBehind(Point tile)
    {
        foreach (xTile.Layers.Layer layer in Place.Map.Layers)
        {
            if (!layer.Id.StartsWith("Front", StringComparison.Ordinal) && !layer.Id.StartsWith("AlwaysFront", StringComparison.Ordinal))
                continue;
            for (int up = 0; up < 2; up++)
            {
                if (tile.X >= 0 && tile.Y - up >= 0 && tile.X < layer.LayerWidth && tile.Y - up < layer.LayerHeight && layer.Tiles[tile.X, tile.Y - up] != null)
                    return true;
            }
        }
        return false;
    }

    /// <summary>They walk next to the farmer, on the side where there is room.</summary>
    protected void Beside(float aside = 58f)
    {
        Point mine = TileOf(MyFeet);
        Vector2? goal = null;
        foreach (int side in new[] { _side, -_side })
        {
            if (!Floor.Contains(new Point(mine.X + side, mine.Y)))
                continue;
            _side = side;
            goal = MyFeet + new Vector2(side * aside, 0f);
            break;
        }
        goal ??= Floor.Contains(mine) ? MyFeet : null;
        if (goal is not { } to)
            return;
        float far = Vector2.Distance(WhoFeet, to);
        if (far < 7f)
            Puppet.Stay(Who, Me.FacingDirection);
        else if (far < 120f)
            Puppet.Walk(Who, to, far > 44f ? 6f : 3.4f);
        else
        {
            // around whatever is in between
            if (Clock > _thinks)
                (_thinks, _way) = (Clock + 330, WayTo(Who.TilePoint, TileOf(to)));
            if (_way is { Count: > 0 } way)
                Puppet.Walk(Who, Feet(way[Math.Min(1, way.Count - 1)]), 6.4f);
        }
    }

    /// <summary>They come to the side of the farmer and stay there.</summary>
    protected IEnumerator Come(double most = 5000)
    {
        for (double since = Clock; Clock - since < most;)
        {
            Beside();
            if (Vector2.Distance(WhoFeet, MyFeet) < 74f && !Me.isMoving())
                break;
            yield return null;
        }
        Puppet.Stay(Who, Who.FacingDirection);
    }

    /// <summary>From a point to another through the air, and what is left of it on the way.</summary>
    protected IEnumerator Fly(Thing thing, Func<Vector2> to, double ms, float high, float height = 0f)
    {
        Vector2 from = thing.At;
        float low = thing.Height;
        for (double since = Clock; Clock - since < ms;)
        {
            float t = Since(since, ms);
            thing.At = Vector2.Lerp(from, to(), t);
            thing.Height = MathHelper.Lerp(low, height, t) + MathF.Sin(t * MathF.PI) * high;
            yield return null;
        }
        (thing.At, thing.Height) = (to(), height);
    }

    /// <summary>Whether something has been reached: with a click, or by walking over it.</summary>
    protected Thing? Reached(IReadOnlyCollection<Thing> all, float near = 42f)
    {
        Thing? mine = Taken();
        return mine != null && all.Contains(mine) ? mine : all.FirstOrDefault(each => each.CanTouch && Vector2.Distance(each.At, MyFeet) < near);
    }
}

/// <summary>Something shines on the ground, and it is not always what it seemed.</summary>
internal sealed class ShinyFind : WalkMishap
{
    private string _item = "(O)80";

    protected override object Words => new { playerName = PlayerName, npcName = Who.displayName, itemName = ItemRegistry.GetDataOrErrorItem(_item).DisplayName };

    internal override IEnumerator Tale()
    {
        string where = Place.Name;
        bool isFunny = Dice.Next(4) == 0;
        _item = isFunny ? Dice.Next(2) == 0 ? "(O)171" : "(O)170"
            : Dice.Next(25) == 0 ? "(O)72"
            : where.Contains("Beach", StringComparison.OrdinalIgnoreCase) ? "(O)393"
            : where.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ? "(O)86" : "(O)80";
        Point spot = Ground(3.4f, 8f).FirstOrDefault(Who.TilePoint);
        Vector2 at = Feet(spot);
        Hop(Who, 5f);
        FaceTo(at);
        Who.doEmote(16);
        Sound("shiny4");
        Thing shine = Put(string.Empty, at, canTouch: true);
        shine.Area = new Rectangle(spot.X * 64, spot.Y * 64, 64, 64);
        Say("living.shiny_find.intro");
        Hint("shiny.hint");
        double glows = 0;
        bool isMine = false;
        for (double since = Clock; Clock - since < 16000 && !isMine;)
        {
            if (Clock > glows)
            {
                glows = Clock + 520;
                LittleThings.Sparkles(Place, at, 1, new Color(255, 236, 160), 18f);
            }
            isMine = Vector2.Distance(MyFeet, at) < 60f;
            if (Taken() == shine && !isMine)
            {
                if (Vector2.Distance(MyFeet, at) < 150f)
                    isMine = true;
                else
                    Game1.addHUDMessage(new HUDMessage(Text("closer"), HUDMessage.error_type) { timeLeft = 2200f });
            }
            yield return null;
        }
        shine.CanTouch = false;
        if (!isMine)
        {
            yield return Say("shiny.mine");
            yield return Go(spot, 3.2f);
        }
        Thing found = Put(_item, at, front: 20f);
        found.HasShadow = true;
        Sound("dirtyHit", volume: 0.6f);
        LittleThings.Puffs(Place, at, new Color(150, 112, 74) * 0.8f, 2);
        yield return Fly(found, () => isMine ? MyFeet : WhoFeet, 520, 60f, 104f);
        Sound(isFunny ? "dwop" : "coin");
        yield return Go(Near(Me.TilePoint, 3f).Where(tile => tile != Me.TilePoint).FirstOrDefault(Who.TilePoint), 3.4f);
        FaceTo();
        if (isFunny)
        {
            Outcome = "funny";
            yield return Say("shiny.funny");
            Things.Remove(found);
            Give(_item);
            Friend(15);
            yield break;
        }
        yield return Ask("living.shiny_find.prompt", ("take", "living.shiny_find.opt_take"), ("keep", "living.shiny_find.opt_keep"));
        if (Answer == "keep")
        {
            Outcome = "kept";
            yield return Fly(found, () => WhoFeet, 420, 30f, 60f);
            Things.Remove(found);
            Sound("coin");
            LittleThings.Hearts(Place, Head, 2);
            Hop(Who, 4f);
            Friend(25);
            yield return Say("living.shiny_find.reply_kept");
            yield break;
        }
        Outcome = "taken";
        Things.Remove(found);
        Give(_item);
        Friend(10);
        yield return Say("living.shiny_find.reply_taken");
    }
}

/// <summary>An animal of the farm has something against a pocket. Or against what is inside of it.</summary>
internal sealed class PocketThief : WalkMishap
{
    internal static FarmAnimal? Near(GameLocation place, Vector2 tile) =>
        (place is Farm farm ? farm.animals.Values : place is AnimalHouse house ? house.animals.Values : Enumerable.Empty<FarmAnimal>())
        .Where(each => Vector2.Distance(each.Tile, tile) <= 7f).OrderBy(each => Vector2.Distance(each.Tile, tile)).FirstOrDefault();

    private FarmAnimal? _animal;
    private Thing? _hide;
    private bool _pulls;

    protected override object Words => new { playerName = PlayerName, npcName = Who.displayName, animalName = _animal?.displayName ?? string.Empty };

    internal override void Tick(double ms)
    {
        if (_animal == null || !_pulls)
            return;
        // whoever runs the farm keeps it still; the others see it where it is
        if (StardewModdingAPI.Context.IsMainPlayer)
        {
            _animal.Halt();
            _animal.pauseTimer = Math.Max(_animal.pauseTimer, 400);
        }
        Rectangle body = _animal.GetBoundingBox();
        body.Inflate(10, 26);
        if (_hide != null)
            (_hide.Area, _hide.At) = (body, new Vector2(body.Center.X, body.Bottom));
        Vector2 mouth = body.Center.ToVector2();
        Puppet.Stay(Who, mouth.X > WhoFeet.X ? 1 : 3);
    }

    internal override IEnumerator Tale()
    {
        if ((_animal = Near(Place, Who.Tile)) == null)
            yield break;
        Rectangle body = _animal.GetBoundingBox();
        Point next = Floor.Where(tile => tile != Me.TilePoint && Math.Abs(Feet(tile).Y - body.Center.Y) < 60f && MathF.Abs(Feet(tile).X - body.Center.X) is var far && far > body.Width / 2f + 14f && far < body.Width / 2f + 90f)
            .OrderBy(tile => Vector2.Distance(Feet(tile), WhoFeet)).FirstOrDefault(Who.TilePoint);
        if (StardewModdingAPI.Context.IsMainPlayer)
            _animal.pauseTimer = 6000;
        yield return Go(next, 3.2f);
        _pulls = true;
        yield return null;
        _animal.makeSound();
        Hop(Who, 4f);
        yield return 320.0;
        Say("living.mischievous_animal.intro");
        Hint("pocket.hint");
        _hide = Put(string.Empty, body.Center.ToVector2(), canTouch: true);
        int strokes = 0;
        double pulls = Clock + 700;
        for (double since = Clock; strokes < 3 && Clock - since < 13000;)
        {
            if (Clock > pulls)
            {
                // it pulls, and they follow the pocket
                pulls = Clock + 1050;
                Who.shake(260);
                Sound("leafrustle", 1500, 0.7f);
                if (Dice.Next(3) == 0)
                    Hop(Who, 3f);
            }
            if (Taken() == _hide)
            {
                if (Vector2.Distance(MyFeet, _hide!.At) > 190f)
                {
                    Game1.addHUDMessage(new HUDMessage(Text("closer"), HUDMessage.error_type) { timeLeft = 2200f });
                    yield return null;
                    continue;
                }
                strokes++;
                since = Clock;
                Sound("dwop", 1100 + strokes * 160);
                LittleThings.Hearts(Place, _hide.At - new Vector2(0f, 60f), 1);
                yield return 380.0;
            }
            yield return null;
        }
        _hide.CanTouch = false;
        Outcome = strokes >= 3 ? "calm" : "laugh";
        Vector2 mouth = _animal.GetBoundingBox().Center.ToVector2() + new Vector2(0f, 16f);
        yield return Say(strokes >= 3 ? "living.mischievous_animal.reply_calm" : "living.mischievous_animal.reply_laugh");
        // it was not the pocket
        Thing carrot = Put("(O)Carrot", WhoFeet);
        carrot.Scale = 2.6f;
        Hold(carrot, Who, 20f);
        Sound("dwop", 1500);
        Who.doEmote(16);
        yield return Say("pocket.carrot");
        yield return Fly(carrot, () => mouth, 460, 40f, 20f);
        Things.Remove(carrot);
        Sound("eat");
        if (!_animal.IsEmoting)
            _animal.doEmote(20);
        _animal.friendshipTowardFarmer.Value = Math.Min(1000, _animal.friendshipTowardFarmer.Value + 15);
        Friend(strokes >= 3 ? 20 : 15);
        yield return 900.0;
    }
}

/// <summary>A stone in the way. It was there first.</summary>
internal sealed class Stumble : WalkMishap
{
    private bool _isDizzy;
    private double _dizzy;

    internal override void Draw(SpriteBatch b)
    {
        if (!_isDizzy)
            return;
        // the stars that everybody sees after a good knock
        float grows = Since(_dizzy, 260);
        Vector2 middle = Game1.GlobalToLocal(Game1.viewport, Head + new Vector2(0f, -6f));
        for (int i = 0; i < 3; i++)
        {
            float turn = (float)Clock / 330f + i * MathF.Tau / 3f;
            Vector2 at = middle + new Vector2(MathF.Cos(turn) * 34f, MathF.Sin(turn) * 11f) * grows;
            b.Draw(Game1.mouseCursors, at, new Rectangle(346, 400, 8, 8), Color.White, 0f, new Vector2(4f), 3f * grows, SpriteEffects.None, (Who.StandingPixel.Y + (MathF.Sin(turn) > 0f ? 6 : -6)) / 10000f);
        }
    }

    internal override IEnumerator Tale()
    {
        Vector2 way = Who.FacingDirection switch { 0 => new(0f, -1f), 1 => new(1f, 0f), 3 => new(-1f, 0f), _ => new(0f, 1f) };
        List<Point> ground = Ground(0f, 9f);
        if (ground.Count == 0)
            yield break;
        Point here = Who.TilePoint;
        Point spot = ground.Where(tile => tile != Me.TilePoint && Vector2.Distance(tile.ToVector2(), here.ToVector2()) is > 1.2f and < 3.4f)
            .OrderByDescending(tile => Vector2.Dot(tile.ToVector2() - here.ToVector2(), way)).FirstOrDefault(ground[0]);
        Thing stone = Put("(O)390", Feet(spot) + new Vector2(0f, 10f));
        (stone.Scale, stone.HasShadow, stone.HasArrow) = (2.6f, true, true);
        yield return Go(spot, 3.6f);
        Sound("clubhit", 1500, 0.8f);
        stone.ShakesUntil = Clock + 200;
        Hop(Who, 6f);
        Who.shake(420);
        LittleThings.Puffs(Place, WhoFeet + new Vector2(0f, 14f), new Color(168, 138, 104) * 0.8f, 3);
        yield return 380.0;
        Sound("thudStep");
        (_isDizzy, _dizzy) = (true, Clock);
        FaceTo();
        yield return Say("living.trail_stumble.intro");
        Say("living.trail_stumble.prompt");
        Hint("stumble.hint");
        Body.CanTouch = Body.HasArrow = true;
        Body.Born = Clock;
        bool isHelped = false;
        for (double since = Clock; Clock - since < 12000 && !isHelped;)
        {
            isHelped = Taken() == Body;
            yield return null;
        }
        Body.CanTouch = Body.HasArrow = false;
        if (isHelped)
        {
            if (Vector2.Distance(MyFeet, WhoFeet) > 90f)
                yield return Come(3500);
            FaceTo();
            Me.faceGeneralDirection(WhoFeet);
        }
        _isDizzy = false;
        Sound("dwop");
        Hop(Who, 5f);
        Outcome = isHelped ? "hand" : "alone";
        if (isHelped)
        {
            LittleThings.Hearts(Place, Head, 2);
            Energy(15f);
        }
        Friend(isHelped ? 25 : 10);
        yield return Say(isHelped ? "living.trail_stumble.reply_hand" : "living.trail_stumble.reply_rest");

        // the stone pays for it
        FaceTo(stone.At);
        Say("stumble.stone");
        stone.CanTouch = true;
        stone.Born = Clock;
        bool isMine = false;
        for (double since = Clock; Clock - since < 11000 && !isMine;)
        {
            isMine = Taken() == stone || Vector2.Distance(MyFeet, stone.At) < 40f && Me.isMoving();
            yield return null;
        }
        stone.CanTouch = false;
        Vector2 from = isMine ? MyFeet : WhoFeet;
        if (!isMine)
        {
            Say("stumble.mine");
            yield return Go(Near(TileOf(stone.At), 2f).Where(tile => tile != TileOf(stone.At)).FirstOrDefault(Who.TilePoint), 3.4f);
            FaceTo(stone.At);
            from = WhoFeet;
            Hop(Who, 4f);
        }
        else if (Vector2.Distance(MyFeet, stone.At) < 200f)
            Me.faceGeneralDirection(stone.At);
        Vector2 push = stone.At - from;
        push = push.Length() < 8f ? way : push / push.Length();
        Sound("clubhit", 1300);
        Vector2 lands = stone.At + push * 430f;
        // water, if there is some that way
        for (float far = 200f; far <= 560f; far += 30f)
        {
            Point tile = TileOf(stone.At + push * far);
            if (!Place.isWaterTile(tile.X, tile.Y))
                continue;
            lands = Feet(tile);
            break;
        }
        for (double since = Clock; Clock - since < 900;)
        {
            stone.Turn += 0.22f;
            float t = Since(since, 900);
            stone.At = Vector2.Lerp(from + push * 30f, lands, t);
            stone.Height = MathF.Sin(t * MathF.PI) * 150f;
            yield return null;
        }
        stone.Height = 0f;
        Point end = TileOf(stone.At);
        bool isWet = Place.isWaterTile(end.X, end.Y);
        if (isWet)
        {
            Sound("dropItemInWater");
            LittleThings.Splash(Place, stone.At);
            Things.Remove(stone);
        }
        else
        {
            Sound("stoneStep");
            foreach (int hop in new[] { 40, 16 })
            {
                Vector2 start = stone.At;
                for (double since = Clock; Clock - since < 90 + hop * 5;)
                {
                    float t = Since(since, 90 + hop * 5);
                    (stone.At, stone.Height) = (start + push * hop * t, MathF.Sin(t * MathF.PI) * hop);
                    stone.Turn += 0.16f;
                    yield return null;
                }
                stone.Height = 0f;
                Sound("stoneStep", volume: 0.6f);
            }
        }
        FaceTo(stone.At);
        yield return Say(isWet ? "stumble.water" : "stumble.far");
        for (double since = Clock; Clock - since < 500;)
        {
            stone.Alpha = 1f - Since(since, 500);
            yield return null;
        }
    }
}

/// <summary>Five flowers, and a crown that stays on for the whole day.</summary>
internal sealed class FlowerCrown : WalkMishap
{
    private const int Many = 5;
    private readonly List<Thing> _flowers = new(), _carried = new();
    private Thing? _crown;

    private static readonly string[] Spring = { "(O)18", "(O)591", "(O)597" }, Summer = { "(O)376", "(O)593", "(O)402" };

    internal override void Tick(double ms)
    {
        for (int i = 0; i < _carried.Count; i++)
        {
            // a bunch in their hands
            Thing flower = _carried[i];
            Hold(flower, Who, 26f + i % 2 * 8f);
            flower.At += new Vector2((i - 2) * 7f, 0f);
            flower.Front += i * 0.5f;
        }
    }

    internal override IEnumerator Tale()
    {
        string[] kinds = LocationClimateHelper.GetEffectiveSeasonKey(Place) == "summer" ? Summer : Spring;
        List<Point> ground = Ground(2f, 9f);
        if (ground.Count < Many)
            yield break;
        yield return Come();
        FaceTo();
        yield return Say("crown.ask");
        var chosen = new List<Point>();
        foreach (Point tile in ground)
        {
            if (chosen.All(other => Vector2.Distance(other.ToVector2(), tile.ToVector2()) > 1.9f))
                chosen.Add(tile);
            if (chosen.Count == Many)
                break;
        }
        for (int i = 0; i < chosen.Count; i++)
        {
            Thing flower = Put(kinds[i % kinds.Length], Feet(chosen[i]) + new Vector2(0f, 16f), canTouch: true);
            flower.Scale = 3f;
            _flowers.Add(flower);
            LittleThings.Sparkles(Place, flower.At - new Vector2(0f, 20f), 1, Color.White, 10f);
            Sound("grassyStep", volume: 0.6f);
            yield return 110.0;
        }
        Hint("crown.hint");
        int picked = 0;
        double theirs = Clock + 6000;
        for (double since = Clock; _flowers.Count > 0 && Clock - since < 45000;)
        {
            foreach (Thing each in _flowers)
                each.Press = new Vector2(1f, Math.Min(1f, Since(each.Born, 400) * 1.2f)) + new Vector2(0f, MathF.Sin((float)Clock / 420f + each.At.X) * 0.03f);
            Thing? flower = Reached(_flowers);
            if (flower == null && Clock > theirs)
            {
                // they pick some too
                Thing near = _flowers.OrderBy(each => Vector2.Distance(each.At, WhoFeet)).First();
                if (Vector2.Distance(near.At, WhoFeet) < 50f)
                    (flower, theirs) = (near, Clock + 4200);
                else
                    Puppet.Walk(Who, Feet(Near(TileOf(near.At), 1.5f).FirstOrDefault(Who.TilePoint)), 3f);
            }
            if (flower != null)
            {
                flower.CanTouch = false;
                flower.Press = Vector2.One;
                _flowers.Remove(flower);
                Sound("harvest");
                Sound("miniharp_note", 1200 + new[] { 0, 200, 400, 700, 900 }[Math.Min(4, picked++)], 0.7f);
                yield return Fly(flower, () => WhoFeet, 380, 60f, 30f);
                _carried.Add(flower);
            }
            yield return null;
        }
        foreach (Thing rest in _flowers)
            Things.Remove(rest);
        yield return Come();
        FaceTo();
        Say("crown.done");
        for (int i = 0; i < 3; i++)
        {
            Who.shake(160);
            Sound("leafrustle", 1200 + i * 200);
            LittleThings.Let(Place, LittleThings.Make(Little.GreenLeaf, WhoFeet - new Vector2(0f, 46f), scale: 2f, motion: new Vector2(i - 1f, 0.8f), fade: 0.012f));
            yield return 640.0;
        }
        foreach (Thing flower in _carried)
            Things.Remove(flower);
        _carried.Clear();
        _crown = Put("crown", WhoFeet, 30f, 40f);
        _crown.Scale = 3.4f;
        Hold(_crown, Who, 24f);
        Sound("coin");
        LittleThings.Sparkles(Place, WhoFeet - new Vector2(0f, 40f), 4, new Color(255, 236, 170));
        yield return 300.0;
        yield return Say("living.wildflower.intro");
        yield return Ask("living.wildflower.prompt", ("wear", "living.wildflower.opt_wear"), ("keep", "living.wildflower.opt_keep"));
        if (Answer == "keep")
        {
            // then they wear it themselves until they get home
            Outcome = "kept";
            yield return Say("living.wildflower.reply_keep");
            Things.Remove(_crown);
            Sound("dwop");
            Give(kinds[0]);
            Friend(20);
            yield break;
        }
        Outcome = "worn";
        Me.Halt();
        Me.faceDirection(2);
        yield return Fly(_crown, () => MyFeet, 620, 70f, 90f);
        Things.Remove(_crown);
        MishapModule.WearCrown();
        Sound("dwop", 1500);
        LittleThings.Shower(Place, MyFeet - new Vector2(0f, 20f), Little.Petal, 8, 60f);
        LittleThings.Hearts(Place, Head, 2);
        Energy(25f);
        Friend(30);
        yield return Say("living.wildflower.reply_wear");
    }
}

/// <summary>All of them have three leaves. All but one.</summary>
internal sealed class LuckyClover : WalkMishap
{
    private readonly List<Thing> _clovers = new();

    internal override IEnumerator Tale()
    {
        // a patch with room around it
        List<Point> ground = Ground(1.6f, 8f);
        Point heart = ground.OrderByDescending(tile => ground.Count(other => Vector2.Distance(other.ToVector2(), tile.ToVector2()) < 2.6f)).FirstOrDefault(new Point(-1, -1));
        List<Point> patch = ground.Where(tile => Vector2.Distance(tile.ToVector2(), heart.ToVector2()) < 3.2f).Take(9).ToList();
        if (patch.Count < 5)
            yield break;
        FaceTo(Feet(heart));
        Hop(Who, 4f);
        Say("clover.ask");
        int lucky = Dice.Next(patch.Count);
        for (int i = 0; i < patch.Count; i++)
        {
            Thing clover = Put(i == lucky ? "clover4" : "clover3", Feet(patch[i]) + new Vector2(Dice.Next(-14, 15), Dice.Next(-4, 18)), canTouch: true);
            (clover.Scale, clover.HasArrow, clover.IsTurned) = (3.4f, false, Dice.Next(2) == 0);
            _clovers.Add(clover);
            Sound("grassyStep", volume: 0.4f);
            yield return 70.0;
        }
        yield return Go(Near(heart, 4f).Where(tile => tile != Me.TilePoint && !patch.Contains(tile)).FirstOrDefault(Who.TilePoint), 3f);
        FaceTo(Feet(heart));
        Hint("clover.hint");
        Thing? found = null;
        bool isMine = false;
        int wrong = 0;
        double helps = Clock + 9000;
        for (double since = Clock; found == null && Clock - since < 42000;)
        {
            foreach (Thing each in _clovers)
                each.Turn = MathF.Sin((float)Clock / 700f + each.At.X * 0.02f) * 0.07f;
            Thing? hand = Taken();
            if (hand != null && _clovers.Contains(hand))
            {
                if (hand.Picture == "clover4")
                    (found, isMine) = (hand, true);
                else
                {
                    hand.CanTouch = false;
                    hand.ShakesUntil = Clock + 320;
                    Sound("leafrustle");
                    helps = Clock + 9000;
                    Say(wrong++ == 0 ? "clover.wrong" : "clover.again");
                    yield return 340.0;
                    yield return Fade(hand);
                }
            }
            else if (Clock > helps)
            {
                // they look at one, and it has three
                helps = Clock + 5200;
                Thing? other = _clovers.FirstOrDefault(static each => each.CanTouch && each.Picture == "clover3");
                if (other == null)
                    break;
                FaceTo(other.At);
                other.CanTouch = false;
                other.ShakesUntil = Clock + 260;
                Sound("leafrustle", 1400);
                yield return 280.0;
                yield return Fade(other);
            }
            yield return null;
        }
        found ??= _clovers.First(static each => each.Picture == "clover4");
        foreach (Thing each in _clovers)
            each.CanTouch = false;
        found.Turn = 0f;
        Sound("shiny4");
        LittleThings.Sparkles(Place, found.At - new Vector2(0f, 20f), 5, new Color(190, 255, 170));
        yield return Fly(found, () => isMine ? MyFeet : WhoFeet, 520, 50f, 106f);
        Hop(Who, 5f);
        FaceTo();
        yield return Say(isMine ? "clover.found" : "living.dropped_keepsake.intro");
        yield return Ask("living.dropped_keepsake.prompt", ("luck", "living.dropped_keepsake.opt_luck"), ("bond", "living.dropped_keepsake.opt_bond"));
        Outcome = Answer == "bond" ? "bond" : "luck";
        if (Outcome == "luck")
        {
            LivingEventManager.ApplyLocalLivingEventBuff("luck");
            Sound("yoba");
        }
        else
            LittleThings.Hearts(Place, Head, 3);
        LittleThings.Shower(Place, found.At, Little.GreenLeaf, 7, 60f);
        Friend(Outcome == "bond" ? 30 : 15);
        yield return Say(Outcome == "bond" ? "living.dropped_keepsake.reply_bond" : "living.dropped_keepsake.reply_luck");
        foreach (Thing each in _clovers.ToList())
            yield return Fade(each, 90);
    }

    private IEnumerator Fade(Thing clover, double ms = 260)
    {
        for (double since = Clock; Clock - since < ms;)
        {
            clover.Alpha = 1f - Since(since, ms);
            yield return null;
        }
        Things.Remove(clover);
        _clovers.Remove(clover);
    }
}

/// <summary>The sun goes down and there is a camera. The first photo never comes out right.</summary>
internal sealed class SunsetPhoto : WalkMishap
{
    private double _flash = -1, _paper = -1, _away = -1;
    private int _view;
    private string _gag = string.Empty;
    private bool _shoots;

    /// <summary>The real one, that can be hung on a wall, is taken by the studio when everything here has been put away.</summary>
    internal override void End()
    {
        if (_shoots && ReferenceEquals(Game1.currentLocation, Place))
            PhotoStudio.Shoot(Me, Who);
    }

    internal override IEnumerator Tale()
    {
        yield return Come();
        FaceTo();
        yield return Say("living.spontaneous_view.intro");
        yield return Ask("living.spontaneous_view.prompt", ("watch", "living.spontaneous_view.opt_watch"), ("photo", "living.spontaneous_view.opt_photo"));
        if (Answer != "photo")
        {
            Outcome = "watched";
            Puppet.Stay(Who, 2);
            Me.faceDirection(2);
            LiveSound.Once("healSound");
            yield return Say("living.spontaneous_view.reply_watch");
            LittleThings.Hearts(Place, Head, 2);
            Energy(15f);
            Friend(25);
            yield return 900.0;
            yield break;
        }

        // the camera stands in front of them, on its three legs
        Point mine = Me.TilePoint;
        Point legs = new[] { 3, 2, 4 }.Select(down => new Point(mine.X, mine.Y + down)).FirstOrDefault(Floor.Contains, new Point(mine.X, mine.Y + 2));
        Thing camera = Put("camera", Feet(legs) + new Vector2(0f, 20f));
        (camera.Scale, camera.HasShadow) = (3f, true);
        Sound("dwop");
        yield return Come(2500);
        Puppet.Stay(Who, 2);
        Me.Halt();
        Me.faceDirection(2);
        Say("photo.ready");
        for (int i = 0; i < 3; i++)
        {
            camera.Frame = 1;
            Sound("smallSelect", 1200 + i * 200);
            yield return 240.0;
            camera.Frame = 0;
            yield return 560.0;
        }
        bool hasRoom = PhotoStudio.HasRoom;
        _gag = !hasRoom ? string.Empty : Dice.Next(2) == 0 ? "gull" : "side";
        if (_gag == "side")
            Puppet.Stay(Who, Who.Position.X > Me.Position.X ? 1 : 3);
        else if (_gag == "gull")
            Sound("seagulls");
        _flash = Clock;
        Sound("cameraNoise");
        yield return 700.0;
        _view = Place is StardewValley.Locations.Beach ? 1 : Place is Farm ? 2 : 0;
        _paper = Clock;
        Sound("newRecipe", volume: 0.5f);
        yield return 2500.0;
        Friend(20);
        if (_gag.Length == 0)
        {
            Outcome = "photo";
            Say("living.spontaneous_view.reply_photo");
        }
        else
        {
            FaceTo();
            Hop(Who, 4f);
            Say("photo." + _gag);
        }
        TakesAnyPress = true;
        Presses();
        for (double since = Clock; Clock - since < 6500 && (Presses() == 0 || Clock - since < 900);)
            yield return null;
        TakesAnyPress = false;
        _away = Clock;
        yield return 420.0;
        if (_gag.Length == 0)
            yield break;
        // and now, without birds
        Outcome = "photo";
        Puppet.Stay(Who, 2);
        _shoots = true;
    }

    internal override void DrawAbove(SpriteBatch b)
    {
        int wide = Game1.viewport.Width, tall = Game1.viewport.Height;
        if (_flash >= 0 && Clock - _flash < 420)
        {
            float t = Since(_flash, 420);
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, wide, tall), Color.White * (0.55f * MathF.Sin(MathF.Min(1f, t * 1.35f) * MathF.PI)));
        }
        if (_paper < 0)
            return;
        MishapArt.Piece paper = MishapArt.Pieces["photo"];
        float comes = MathHelper.SmoothStep(0f, 1f, Since(_paper, 420)) - (_away >= 0 ? MathHelper.SmoothStep(0f, 1f, Since(_away, 400)) : 0f);
        const float size = 5f;
        var at = new Vector2(MathF.Round(wide - paper.Width * size - 150f), MathF.Round(tall - (paper.Height * size + 120f) * comes));
        b.Draw(Game1.staminaRect, new Rectangle((int)at.X + 10, (int)at.Y + 10, (int)(paper.Width * size), (int)(paper.Height * size)), Color.Black * 0.3f);
        b.Draw(MishapArt.Sheet, at, paper.Frame(_view), Color.White, 0f, Vector2.Zero, size, SpriteEffects.None, 0.98f);

        // the two of them, on the same grass
        bool isLeft = Who.Position.X < Me.Position.X;
        Vector2 floor = at + new Vector2(29f, 48f) * size;
        DrawMe(b, floor + new Vector2(isLeft ? 46f : -46f, 0f), size);
        int turned = _gag == "side" ? isLeft ? 12 : 4 : 0;
        int w = Who.Sprite.SpriteWidth, h = Who.Sprite.SpriteHeight;
        b.Draw(Who.Sprite.Texture, floor + new Vector2(isLeft ? -46f : 46f, 0f), Game1.getSourceRectForStandardTileSheet(Who.Sprite.Texture, turned, w, h), Color.White, 0f, new Vector2(w / 2f, h), 4f, SpriteEffects.None, 0.985f);
        if (_gag == "gull")
        {
            MishapArt.Piece gull = MishapArt.Pieces["gull"];
            b.Draw(MishapArt.Sheet, at + new Vector2(isLeft ? 14f : 6f, 50f - gull.Height * 1.4f + 0.4f) * size, gull.Frame(0) with { Height = gull.Height }, Color.White, 0f, Vector2.Zero, size * 1.4f, SpriteEffects.None, 0.988f);
        }

        // it comes out dark, and little by little there is a photo
        float dark = 1f - Since(_paper + 300, 2100);
        if (dark > 0f)
            b.Draw(Game1.staminaRect, new Rectangle((int)(at.X + 4f * size), (int)(at.Y + 4f * size), (int)(50f * size), (int)(46f * size)), null, new Color(58, 44, 40) * MathF.Pow(dark, 0.7f), 0f, Vector2.Zero, SpriteEffects.None, 0.99f);
        string when = Game1.Date.Localize();
        Vector2 long_ = Game1.smallFont.MeasureString(when);
        float fits = Math.Min(0.85f, 50f * size / Math.Max(1f, long_.X));
        b.DrawString(Game1.smallFont, when, at + new Vector2(29f, 57.5f) * size, new Color(104, 78, 72), 0f, long_ / 2f, fits, SpriteEffects.None, 0.991f);
    }

    private void DrawMe(SpriteBatch b, Vector2 feet, float size)
    {
        bool before = FarmerRenderer.isDrawingForUI;
        FarmerRenderer.isDrawingForUI = true;
        Me.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(0, 0, secondaryArm: false, flip: false), 0, new Rectangle(0, 0, 16, 32), feet + new Vector2(-32f, -124f), Vector2.Zero, 0.986f, 2, Color.White, 0f, 1f, Me);
        FarmerRenderer.isDrawingForUI = before;
    }
}

/// <summary>One umbrella, two people, and all the puddles in the world.</summary>
internal sealed class SharedUmbrella : WalkMishap
{
    private Thing? _top, _stick;
    private double _opens;
    private bool _follows;
    private readonly List<Thing> _puddles = new();

    internal override void Tick(double ms)
    {
        if (_follows)
            Beside(50f);
        if (_top == null || _stick == null)
            return;
        bool isNear = Vector2.Distance(WhoFeet, MyFeet) < 118f;
        Vector2 middle = isNear ? (WhoFeet + MyFeet) / 2f : WhoFeet;
        middle.Y = isNear ? Math.Max(WhoFeet.Y, MyFeet.Y) : WhoFeet.Y;
        // it goes from one to the other without jumping
        float pull = 1f - MathF.Pow(0.80f, (float)(ms / 16.7));
        float lift = MathF.Sin((float)Clock / 520f) * 2f;
        _top.At = new Vector2(MathHelper.Lerp(_top.At.X, middle.X, pull), middle.Y);
        (_top.Height, _top.Front) = (88f + lift, 70f);
        float open = Since(_opens, 340);
        _top.Press = new Vector2(0.15f + 0.85f * open + 0.12f * MathF.Sin(open * MathF.PI), 0.6f + 0.4f * open);
        (_stick.At, _stick.Height, _stick.Front) = (new Vector2(MathHelper.Lerp(WhoFeet.X, _top.At.X, 0.55f), middle.Y), 34f + lift, 66f);
        _stick.Turn = Math.Clamp((_top.At.X - _stick.At.X) / 160f, -0.4f, 0.4f);
        // the drops jump on the cloth
        if (open >= 1f && Dice.Next(100) < ms * 1.3)
            LittleThings.Let(Place, LittleThings.Make(Little.Splash, _top.At + new Vector2(Dice.Next(-70, 71), -88f - 60f - Dice.Next(14)), new Color(190, 220, 250) * 0.8f, scale: 1.4f, depth: 0.99f));
    }

    internal override IEnumerator Tale()
    {
        yield return Come();
        _top = Put("umbrella", WhoFeet, 88f, 70f);
        _stick = Put("stick", WhoFeet, 34f, 66f);
        _top.Scale = 3.6f;
        _opens = Clock;
        Sound("dwop");
        _follows = true;
        yield return Say("living.umbrella.intro");
        _follows = false;
        yield return Ask("living.umbrella.prompt", ("close", "living.umbrella.opt_close"), ("splash", "living.umbrella.opt_splash"));
        _follows = true;
        if (Answer != "splash")
        {
            Outcome = "close";
            Hint("umbrella.walk");
            yield return Say("living.umbrella.reply_close");
            LittleThings.Hearts(Place, Head, 2);
            Energy(20f);
            Friend(30);
            // as long as the farmer wants to go on like that, but not forever
            for (double since = Clock; Clock - since < 26000;)
                yield return null;
            yield return Shut();
            yield break;
        }

        Outcome = "splash";
        Say("living.umbrella.reply_splash");
        yield return Shut();
        _follows = false;
        var chosen = new List<Point>();
        foreach (Point tile in Ground(2f, 12f))
        {
            if (chosen.All(other => Vector2.Distance(other.ToVector2(), tile.ToVector2()) > 2.4f))
                chosen.Add(tile);
            if (chosen.Count == 9)
                break;
        }
        foreach (Point tile in chosen)
        {
            Thing puddle = Put(Dice.Next(3) == 0 ? "puddle2" : "puddle3", Feet(tile) + new Vector2(0f, 24f), front: -60f, canTouch: true);
            (puddle.HasArrow, puddle.IsTurned) = (false, Dice.Next(2) == 0);
            _puddles.Add(puddle);
        }
        Hint("umbrella.hint");
        int all = 0;
        double theirs = Clock + 500;
        for (double since = Clock; _puddles.Count > 0 && Clock - since < 34000;)
        {
            foreach (Thing each in _puddles)
                each.Press = Vector2.One * (0.3f + 0.7f * Since(each.Born, 600));
            Thing? mine = _puddles.FirstOrDefault(each => Vector2.Distance(each.At - new Vector2(0f, 24f), MyFeet) < 46f);
            Taken();
            if (mine != null)
            {
                Me.jumpWithoutSound(4f);
                Jump(mine, all++);
            }
            if (_puddles.Count > 0 && Clock > theirs)
            {
                Thing near = _puddles.OrderBy(each => Vector2.Distance(each.At, WhoFeet)).First();
                Vector2 to = near.At - new Vector2(0f, 24f);
                if (Vector2.Distance(to, WhoFeet) < 24f)
                {
                    theirs = Clock + 700;
                    Hop(Who, 5f);
                    Jump(near, all++);
                }
                else if (WayTo(Who.TilePoint, TileOf(to)) is { Count: > 0 } way)
                    Puppet.Walk(Who, Feet(way[0]), 4f);
                else
                    theirs = Clock + 900;
            }
            yield return null;
        }
        LivingEventManager.GrantBuffCoopSafe(Me, "speed");
        Friend(25);
        yield return Come();
        FaceTo();
        yield return Say("umbrella.done");
    }

    private void Jump(Thing puddle, int which)
    {
        _puddles.Remove(puddle);
        Things.Remove(puddle);
        Vector2 at = puddle.At - new Vector2(0f, 14f);
        Sound("waterSlosh", 1000 + which % 5 * 130);
        LittleThings.Splash(Place, at, 6f);
        LittleThings.Splash(Place, at + new Vector2(-34f, 6f), 3f);
        LittleThings.Splash(Place, at + new Vector2(34f, 4f), 3f);
    }

    private IEnumerator Shut()
    {
        if (_top == null || _stick == null)
            yield break;
        Sound("dwop", 900);
        for (double since = Clock; Clock - since < 260;)
        {
            _top.Alpha = _stick.Alpha = 1f - Since(since, 260);
            yield return null;
        }
        Things.Remove(_top);
        Things.Remove(_stick);
        _top = _stick = null;
    }
}
