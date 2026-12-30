using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>A neighbour in the shop or on the way to it, only for the eyes of this screen: the real one goes on with their day.</summary>
internal sealed class Passerby : ScreenBody
{
    internal NPC Real { get; }
    internal GrownChildProfile Child { get; }

    /// <summary>Nothing for whoever is behind the counter.</summary>
    internal Visit? Visit { get; }
    internal ShopLeg? Leg { get; set; }
    internal bool IsSeated => Leg?.Step == ShopStep.Sits && !IsWalking;
    internal bool HasBag => Visit is { Item: not Visit.Nothing } && Leg?.Step is ShopStep.Leaves or ShopStep.GoesHome or ShopStep.GoesToSit;

    internal Passerby(NPC real, GrownChildProfile child, Visit? visit, GameLocation place, Vector2 at)
        : base(new AnimatedSprite("Characters\\Toddler", 0, 16, 32), place, at, "vb_shop_" + real.Name, real.displayName)
    {
        (Real, Child, Visit) = (real, child, visit);
        Sprite.spriteTexture = real.Sprite.Texture;
        Portrait = real.Portrait;
    }

    internal void Turn(Vector2 toward)
    {
        Vector2 way = toward - Position;
        FacingDirection = Math.Abs(way.X) > Math.Abs(way.Y) ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0;
    }
}

/// <summary>
/// The neighbours who come to the shops of the children. They walk over the farm, look at the shelf, pay, sit down for a while
/// and go home. Each screen moves its own by the clock, and nothing of it is saved.
/// </summary>
internal static class ShopFolk
{
    private const float Reach = 3f, Ear = 7f;

    private sealed class Screen
    {
        public GameLocation? Place;
        public int Date = -1;
        public readonly List<Passerby> All = new();
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);
        public readonly List<(double At, NPC Who, string Words, int Ms)> Lines = new();
        public readonly Dictionary<string, (string Where, List<Visit> Of, List<(Visit Visit, List<ShopLeg> Legs)> Days)> Plans = new(StringComparer.Ordinal);

        /// <summary>Whoever was behind the counter goes out when the child arrives.</summary>
        public readonly Dictionary<Passerby, (Point[] Way, float Far)> Leaving = new();
    }

    private static readonly PerScreen<Screen> Screens = new(static () => new Screen());

    internal static IReadOnlyList<Passerby> All => Screens.Value.All;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Forget() => Screens.ResetAllScreens();

    internal static void NewDay() => Screens.Value = new Screen { Date = Game1.Date.TotalDays };

    internal static bool IsDone(string what) => Screens.Value.Done.Contains(what);

    internal static bool Do(string what) => Screens.Value.Done.Add(what);

    // ------------------------------------------------------------------ who keeps the shop
    /// <summary>Whether the child is behind the counter.</summary>
    private static NPC? ChildAt(GrownChildProfile child, GameLocation place) =>
        FamilyLife.NpcOf(child) is { IsInvisible: false } who && ReferenceEquals(who.currentLocation, place) ? who : null;

    /// <summary>Whoever can serve right now: the child or whoever they are married to.</summary>
    internal static NPC? Keeper(GrownChildProfile child) => Game1.currentLocation is { } place && ShopHouse.Is(place)
        ? (NPC?)ChildAt(child, place) ?? All.FirstOrDefault(each => each.Visit == null && !Screens.Value.Leaving.ContainsKey(each)) : null;

    private static bool IsPartnerThere(GrownChildProfile child) => child.IsMarried && Game1.timeOfDay is >= 900 and < 1730 && !Utility.isFestivalDay() && ShopHouse.IsOpen(child);

    // ------------------------------------------------------------------ every moment
    internal static void Tick(uint ticks)
    {
        Screen screen = Screens.Value;
        GameLocation? place = Game1.currentLocation;
        if (screen.Date != Game1.Date.TotalDays)
            Screens.Value = screen = new Screen { Date = Game1.Date.TotalDays };
        if (place == null || Game1.eventUp || !FamilyLife.IsOn || !(ShopHouse.Is(place) || place.buildings.Any(ShopHouse.IsOne)))
        {
            Clear(screen);
            return;
        }
        float now = SchoolDays.Clock;
        if (!ReferenceEquals(screen.Place, place))
        {
            Clear(screen);
            screen.Place = place;
            Gather(screen, place, now);
        }
        else if (ticks % 10 == 0)
        {
            Gather(screen, place, now);
        }
        for (int i = screen.All.Count - 1; i >= 0; i--)
            Move(screen, screen.All[i], now);
        Speak(screen, place);
        if (!Moment.IsFree || GameHost.IsOn || ticks % 20 != 0)
            return;
        foreach (Passerby one in screen.All.ToArray())
            Notice(screen, one, ticks);
        Welcome(screen, place);
    }

    private static void Clear(Screen screen)
    {
        screen.All.Clear();
        screen.Lines.Clear();
        screen.Leaving.Clear();
        screen.Place = null;
    }

    private static void Gather(Screen screen, GameLocation place, float now)
    {
        var stay = new HashSet<Passerby>(screen.Leaving.Keys);
        string name = place.NameOrUniqueName;
        IEnumerable<GrownChildProfile> children = ShopHouse.Is(place) ? new[] { ShopHouse.ChildOf(place) }.OfType<GrownChildProfile>() : GrownChildRegistryService.Instance.GetAllProfiles().Where(static each => each is { IsIndependent: true });
        foreach (GrownChildProfile child in children)
        {
            if (ShopHouse.Standing(child) is not { } shop || ShopBook.Of(child) is not { } book || book.Day != Game1.Date.TotalDays)
                continue;
            foreach (var (visit, legs) in PlanOf(screen, child, book, shop))
            {
                if (legs.FirstOrDefault(each => now >= each.From && now < each.To && each.Place == name) is not { } leg)
                    continue;
                string who = "vb_shop_" + visit.Who;
                // lunch is for the child: it waits until they are behind the counter
                if (visit.Errand == Errand.BringsLunch && ShopHouse.Is(place) && (ChildAt(child, place) == null || screen.All.Any(static each => each.Visit == null)))
                    continue;
                Passerby? body = screen.All.FirstOrDefault(each => each.Name == who);
                if (body == null)
                {
                    // nobody is in two places at once
                    if (Game1.getCharacterFromName(visit.Who) is not { } real || real.Sprite?.Texture == null || ReferenceEquals(real.currentLocation, place)
                        || GrownChildControlArbiter.GetActiveOwner(visit.Who) == ChildControlOwner.CompanionOrJob)
                        continue;
                    (Vector2 at, int facing) = leg.Where(now);
                    body = new Passerby(real, child, visit, place, at) { FacingDirection = facing };
                    screen.All.Add(body);
                }
                body.Leg = leg;
                stay.Add(body);
            }
            if (!ShopHouse.Is(place))
                continue;
            // whoever shares their life looks after the shop while the child is out
            Passerby? partner = screen.All.FirstOrDefault(static each => each.Visit == null);
            bool isAlone = ChildAt(child, place) == null;
            if (partner != null && isAlone && !screen.Leaving.ContainsKey(partner) && IsPartnerThere(child))
            {
                stay.Add(partner);
            }
            else if (partner != null && !screen.Leaving.ContainsKey(partner))
            {
                screen.Leaving[partner] = (ShopWalk.Way(place, partner.TilePoint, ShopWalk.Entry), 0f);
                stay.Add(partner);
                partner.Say(I18n.Get("shop.child.partner.goes", FamilyLife.TokensFor(Game1.player, child, null, null)), 2600);
            }
            else if (partner == null && isAlone && IsPartnerThere(child) && screen.All.All(each => each.Real.Name != child.PartnerNpcId) && Game1.getCharacterFromName(child.PartnerNpcId) is { } mate && mate.Sprite?.Texture != null && !ReferenceEquals(mate.currentLocation, place)
                && GrownChildControlArbiter.GetActiveOwner(mate.Name) != ChildControlOwner.CompanionOrJob)
            {
                var body = new Passerby(mate, child, null, place, ShopWalk.Behind.ToVector2() * 64f);
                screen.All.Add(body);
                stay.Add(body);
            }
        }
        screen.All.RemoveAll(each => !stay.Contains(each));
    }

    /// <summary>The ways of today are looked for once.</summary>
    private static List<(Visit Visit, List<ShopLeg> Legs)> PlanOf(Screen screen, GrownChildProfile child, ShopBook book, (Building House, GameLocation Place, GameLocation Inside) shop)
    {
        // the shop can move in the middle of the day
        string where = $"{shop.Place.NameOrUniqueName}/{shop.House.tileX.Value}/{shop.House.tileY.Value}";
        if (screen.Plans.TryGetValue(child.ChildNpcId, out var known) && known.Where == where && known.Of.SequenceEqual(book.Visits))
            return known.Days;
        Point[]? road = book.Visits.Count == 0 ? null : ShopWalk.Road(shop.Place, shop.House);
        List<(Visit, List<ShopLeg>)> days = book.Visits.Select((visit, i) => (visit, ShopWalk.For(visit, i, shop.House, shop.Place, shop.Inside, road))).ToList();
        screen.Plans[child.ChildNpcId] = (where, book.Visits.ToList(), days);
        return days;
    }

    private static void Move(Screen screen, Passerby body, float now)
    {
        body.Breathe(Game1.currentGameTime);
        if (screen.Leaving.TryGetValue(body, out var leave))
        {
            float far = leave.Far + (body.IsStaying ? 0f : 0.034f);
            screen.Leaving[body] = (leave.Way, far);
            if (far >= leave.Way.Length - 1)
            {
                screen.Leaving.Remove(body);
                screen.All.Remove(body);
                Game1.playSound("doorClose");
                return;
            }
            Point from = leave.Way[(int)far], to = leave.Way[(int)far + 1];
            body.Toward(Vector2.Lerp(from.ToVector2(), to.ToVector2(), far - (int)far) * 64f, to.X > from.X ? 1 : to.X < from.X ? 3 : to.Y < from.Y ? 0 : 2);
            return;
        }
        if (body.IsStaying || body.Leg is not { } leg)
            return;
        (Vector2 at, int facing) = leg.Where(now);
        body.Toward(at, facing);
    }

    // ------------------------------------------------------------------ what is heard
    private static void Speak(Screen screen, GameLocation place)
    {
        for (int i = screen.Lines.Count - 1; i >= 0; i--)
        {
            var (at, who, words, ms) = screen.Lines[i];
            if (Now < at)
                continue;
            screen.Lines.RemoveAt(i);
            if (ReferenceEquals(who.currentLocation, place) && !who.IsInvisible && Moment.IsFree)
                ModEntry.ConversationBridge.ShowCompanionBubble(who, words, ms);
        }
    }

    internal static void Later(double wait, NPC? who, string words, int ms = 2700)
    {
        if (who != null)
            Screens.Value.Lines.Add((Now + wait, who, words, ms));
    }

    /// <summary>The same words on every screen, and other ones on other days.</summary>
    private static string One(Passerby one, string key, int many, object tokens) => I18n.Get($"shop.child.{key}.v{1 + (Game1.Date.TotalDays + (one.Visit?.At ?? 0) + one.Real.Name.Length) % many}", tokens);

    /// <summary>What each one says once in every part of the visit.</summary>
    private static void Notice(Screen screen, Passerby one, uint ticks)
    {
        if (one.Leg is not { } leg || one.Visit is not { } visit || screen.Leaving.ContainsKey(one))
            return;
        Dictionary<string, object> tokens = ShopTalk.Tokens(one.Child, one.Real);
        string part = one.Child.ChildNpcId + visit.Who + leg.Step;
        bool isNear = Vector2.Distance(one.Tile, Game1.player.Tile) < Ear;
        if (visit.Errand == Errand.BringsLunch)
        {
            BringLunch(screen, one, leg.Step, part, tokens);
            return;
        }
        switch (leg.Step)
        {
            case ShopStep.Comes or ShopStep.GoesHome when isNear && Vector2.Distance(one.Tile, Game1.player.Tile) < 5f && screen.Done.Add(part):
                one.Say(One(one, leg.Step == ShopStep.Comes ? "comes" : visit.Item == Visit.Nothing ? "home.nothing" : "home", leg.Step == ShopStep.Comes || visit.Item != Visit.Nothing ? 3 : 1, tokens));
                break;
            case ShopStep.Enters when screen.Done.Add(part):
                Game1.playSound("doorOpen");
                Later(500, one, One(one, "enters", 5, tokens), 2400);
                break;
            case ShopStep.Looks when visit.Errand != Errand.Buys && !screen.Done.Contains(ShopTalk.Helped(one)):
                if (ticks % 240 == 0)
                    CloudThought.Show(one, visit.Errand == Errand.IsShort ? "(O)GoldCoin" : "own:talk", 4600, CloudMood.Sunny);
                if (screen.Done.Add(part) && ShopTalk.Need(one) is { } need)
                    Later(1200, one, need, 4200);
                break;
            case ShopStep.Looks when visit.Item is >= 0 and < Visit.Yours && !one.IsWalking && visit.Item < ShopShelf.Of(one.Child).Count && screen.Done.Add(part):
                tokens["item"] = ShopShelf.Of(one.Child)[visit.Item].Item.DisplayName;
                Later(300, one, One(one, "looks", 6, tokens), 3000);
                break;
            case ShopStep.Looks when visit.Item is Visit.Nothing or Visit.Yours && !one.IsWalking && screen.Done.Add(part):
                bool isYours = visit.Item == Visit.Yours && ShopShelf.Yours(one.Child) is { Count: > 0 } things && (tokens["item"] = things[0].DisplayName) != null;
                Later(300, one, One(one, isYours ? "yours" : "browses", 3, tokens), 3000);
                break;
            case ShopStep.Pays when !one.IsWalking && screen.Done.Add(part):
                NPC? keeper = Keeper(one.Child);
                Later(100, one, One(one, keeper == null ? "pays.nobody" : "pays", keeper == null ? 2 : 5, tokens), 2300);
                if (keeper != null)
                    Later(2300, keeper, One(one, "thanks", 5, tokens), 2300);
                DelayedAction.functionAfterDelay(() =>
                {
                    if (ReferenceEquals(Game1.currentLocation, one.currentLocation))
                        Game1.playSound("purchaseClick");
                }, 1700);
                break;
            case ShopStep.Sits when one.IsSeated && screen.Done.Add(part):
                Later(700, one, One(one, "sits", 4, tokens), 3000);
                break;
            case ShopStep.Leaves when screen.Done.Add(part):
                Later(200, one, One(one, "leaves", 4, tokens), 2200);
                break;
        }
    }

    /// <summary>The one who shares their life comes with lunch: what they say to each other.</summary>
    private static void BringLunch(Screen screen, Passerby one, ShopStep step, string part, Dictionary<string, object> tokens)
    {
        int which = 1 + Game1.Date.TotalDays % 3;
        string? says = step switch
        {
            ShopStep.Enters => "comes",
            ShopStep.Pays when !one.IsWalking => "gives",
            ShopStep.Sits when one.IsSeated => "sits",
            ShopStep.Leaves => "leaves",
            _ => null
        };
        if (says == null || !screen.Done.Add(part))
            return;
        Later(300, one, I18n.Get($"shop.child.lunch.{says}.v{which}", tokens), 3400);
        if (step == ShopStep.Enters)
            Game1.playSound("doorOpen");
        if (step != ShopStep.Pays)
            return;
        Later(3600, FamilyLife.NpcOf(one.Child), I18n.Get($"shop.child.lunch.thanks.v{which}", tokens), 3400);
        DelayedAction.functionAfterDelay(() =>
        {
            if (FamilyLife.NpcOf(one.Child) is { } child && ReferenceEquals(Game1.currentLocation, child.currentLocation))
                CloudThought.Show(child, "own:heart", 2600, CloudMood.Love);
        }, 7000);
    }

    /// <summary>Whoever keeps the shop says hello when the player comes in.</summary>
    private static void Welcome(Screen screen, GameLocation place)
    {
        if (!ShopHouse.Is(place) || ShopHouse.ChildOf(place) is not { } child || Keeper(child) is not { } keeper || !screen.Done.Add($"hello{Game1.timeOfDay / 200}{keeper.Name}"))
            return;
        bool isMine = child.OwnerFarmerId == Game1.player.UniqueMultiplayerID, isChild = keeper is not Passerby;
        string key = !isMine ? "hello.other.v" : isChild ? "hello.v" : "hello.partner.v";
        int many = !isMine ? 2 : isChild ? 6 : 3;
        // the first time, what the box is for
        if (isMine && isChild && Game1.player.modData.TryAdd("juxxan3.ValleyBuddies/shopHello", "1"))
            Later(4600, keeper, I18n.Get("shop.child.hello.box", ShopTalk.Tokens(child, keeper)), 5200);
        Later(500, keeper, I18n.Get("shop.child." + key + (1 + (Game1.Date.TotalDays + Game1.timeOfDay / 200) % many), ShopTalk.Tokens(child, keeper)), 3600);
    }

    // ------------------------------------------------------------------ a click
    private static Passerby? At(Vector2 world)
    {
        foreach (Passerby one in All)
        {
            if (one.Visit != null && Vector2.Distance(one.Tile, Game1.player.Tile) < Reach && new Rectangle((int)one.Position.X, (int)one.Position.Y - 76, 64, 132).Contains(world))
                return one;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => All.Count > 0 && At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (All.Count == 0 || ((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } one)
            return false;
        one.Stay(2600);
        if (!one.IsSeated)
            one.Turn(Game1.player.Position);
        ShopTalk.With(one);
        return true;
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b)
    {
        foreach (Passerby one in All)
            DrawOne(b, one);
    }

    internal static void DrawAbove(SpriteBatch b)
    {
        foreach (Passerby one in All)
            one.drawAboveAlwaysFrontLayer(b);
    }

    private static void DrawOne(SpriteBatch b, Passerby one)
    {
        if (!Utility.isOnScreen(one.Position, 160) || one.Real.Sprite?.Texture is not { } sheet)
            return;
        double age = Now + one.Name.Length * 370;
        int row = one.FacingDirection switch { 0 => 2, 1 => 1, 3 => 3, _ => 0 }, step = one.IsWalking ? (int)(age / 150) % 4 : 0;
        var piece = new Rectangle(step * 16, row * 32, 16, one.IsSeated ? 25 : 32);
        float layer = (one.Position.Y + 32f) / 10000f, low = one.IsSeated ? 20f : 0f;
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, one.Position);
        if (!one.IsSeated)
            b.Draw(Game1.shadowTexture, at + new Vector2(32f, 44f), null, Color.White * 0.9f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), 3.4f, SpriteEffects.None, layer - 1E-05f);
        b.Draw(sheet, at + new Vector2(0f, low - 80f + one.Hop), piece, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer);
        if (one.HasBag && !one.IsSeated)
        {
            bool isBack = one.FacingDirection == 0;
            b.Draw(ShopInside.Bits, at + new Vector2(one.FacingDirection == 3 ? 0f : 34f, 2f + (step % 2 == 1 ? 2f : 0f)), ShopInside.Bag, Color.White, 0f, Vector2.Zero, 2.4f, SpriteEffects.None, layer + (isBack ? -5E-06f : 1E-05f));
        }
    }
}
