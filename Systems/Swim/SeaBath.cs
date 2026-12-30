using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Swim;

/// <summary>
/// Bathing together. In the sea it takes the player in and out, because the game only knows how to do that in the spa. And in
/// both places the two of them talk and splash each other. Nothing of this is ever saved.
/// </summary>
internal static class SeaBath
{
    /// <summary>How long the player has to reach the water before the plan is forgotten.</summary>
    private const double Patience = 45000;

    private enum Phase { Going, HopIn, In, HopOut }

    private sealed class Bath
    {
        internal string Place = string.Empty;
        internal SwimPlace Water = null!;
        internal Phase Phase;
        internal bool IsPool, IsLeaving;
        internal double Since, WordsAt, SplashAt, RestUntil, AnswerAt;
        internal NPC? Answers;
        internal SwimPlace.Way Way;
        internal Vector2 From, To;
        internal Vector2? Goal;
        internal int Hop, Pushing, Still;
    }

    private static readonly PerScreen<Bath?> Baths = new();
    private static Texture2D? _shadow;

    private static double Now => Swimmers.Now;

    /// <summary>The player has said yes and is on the way to the water.</summary>
    internal static bool IsGoing => Baths.Value is { Phase: Phase.Going or Phase.HopIn };

    /// <summary>The player is in the sea.</summary>
    internal static bool IsOn => Baths.Value is { IsPool: false, Phase: not Phase.Going };

    internal static bool CanOffer(NPC who)
    {
        GameLocation? place = Game1.currentLocation;
        Farmer me = Game1.player;
        return place != null && SwimPlace.IsSeaside(place) && ReferenceEquals(who.currentLocation, place) && Swimmers.CanSwim(who)
            && SwimPlace.IsGoodWeather(place) && !Game1.eventUp && !me.isRidingHorse() && me.health > 0 && !me.swimming.Value && Game1.timeOfDay < 2500
            && SwimPlace.Of(place) is { } water && Vector2.Distance(water.Nearest(me.Tile).Dry.ToVector2(), me.Tile) < 32f;
    }

    /// <summary>From the wheel: into the sea, or out of it.</summary>
    internal static void Choose(NPC who)
    {
        Farmer me = Game1.player;
        if (Baths.Value is { IsPool: false, Phase: Phase.In } bath)
        {
            Leave(bath, bath.Water.Nearest(me.Tile, me.TilePoint));
            return;
        }
        if (!CanOffer(who) || SwimPlace.Of(Game1.currentLocation) is not { } water)
            return;
        Baths.Value = new Bath { Place = Game1.currentLocation.NameOrUniqueName, Water = water, Since = Now };
        me.bathingClothes.Value = true;
        Swimmers.Say(who, "yes", 3);
        Game1.addHUDMessage(new HUDMessage(I18n.Get("swim.how"), HUDMessage.newQuest_type));
    }

    internal static void Tick()
    {
        Farmer me = Game1.player;
        GameLocation? place = Game1.currentLocation;
        if (Baths.Value is not { } bath)
        {
            // the game itself takes care of the pool of the spa: here only the talking and the splashing
            if (me.swimming.Value && SwimPlace.IsPool(place) && SwimPlace.Of(place) is { } pool)
                Baths.Value = Settle(new Bath { Place = place!.NameOrUniqueName, Water = pool, IsPool = true });
            return;
        }
        if (place == null || place.NameOrUniqueName != bath.Place || Game1.eventUp || me.isRidingHorse() || me.health <= 0)
        {
            Stop();
            return;
        }
        switch (bath.Phase)
        {
            case Phase.Going:
                Approach(bath, me);
                break;
            case Phase.In:
                Bathe(bath, me, place);
                break;
            default:
                Fly(bath, me, place);
                break;
        }
    }

    /// <summary>Whether the sea holds the player: nobody swims further than this.</summary>
    internal static bool Holds(Farmer who, GameLocation place, Rectangle box)
    {
        if (!who.IsLocalPlayer || Baths.Value is not { IsPool: false, Phase: Phase.In } bath || place.NameOrUniqueName != bath.Place)
            return false;
        return !Has(box.Left, box.Top) || !Has(box.Right - 1, box.Top) || !Has(box.Left, box.Bottom - 1) || !Has(box.Right - 1, box.Bottom - 1);

        bool Has(int x, int y) => bath.Water.IsWater(new Point(x / 64, y / 64));
    }

    /// <summary>A click splashes whoever is near. A finger on the sand gets out, and a finger on the water swims there.</summary>
    internal static bool Press(SButton button, Vector2 world)
    {
        if (Baths.Value is not { Phase: Phase.In, IsLeaving: false } bath || Game1.activeClickableMenu != null)
            return false;
        bool isTap = PhoneScreen.IsTap(button);
        if (!isTap && !button.IsUseToolButton())
            return false;
        Farmer me = Game1.player;
        GameLocation place = Game1.currentLocation;
        bool isPad = button.TryGetController(out _);
        Vector2 mine = Swimmers.Feet(me);
        NPC? near = isPad ? Swimmers.Nearest(place, mine, 4.5f) : Swimmers.Nearest(place, world, 1.7f);
        if (near != null && Vector2.Distance(Swimmers.Feet(near), mine) > 5.5f * 64f)
            near = null;
        if (isTap)
        {
            // a finger right on somebody is to talk to them
            if (near != null && Vector2.Distance(Swimmers.Feet(near) - new Vector2(0f, 24f), world) < 40f)
                return false;
            if (near == null)
            {
                if (!bath.IsPool)
                    PointTo(bath, me, world);
                return false;
            }
        }
        if (Now < bath.RestUntil)
            return true;
        bath.RestUntil = Now + 550;
        Vector2 gap = world - mine;
        Vector2 at = near != null ? Swimmers.Feet(near) - new Vector2(0f, 20f)
            : isPad || gap.Length() < 1f ? mine + Ahead(me.FacingDirection) * 110f
            : mine + gap / gap.Length() * Math.Min(gap.Length(), 170f);
        if (!me.isMoving())
            me.faceGeneralDirection(at);
        Splash(place, mine, at, near);
        if (near != null && bath.Answers == null)
            (bath.Answers, bath.AnswerAt) = (near, Now + 950);
        return true;
    }

    internal static void Draw(SpriteBatch b, GameLocation? place)
    {
        // the spa already paints the ripples of its bathers
        if (place == null || SwimPlace.IsPool(place))
            return;
        foreach (Farmer who in place.farmers)
        {
            if (who.swimming.Value)
                Ripple(b, who.Position + new Vector2(0f, 32f));
        }
        foreach (NPC who in place.characters)
        {
            if (who.swimming.Value)
                Ripple(b, who.Position + new Vector2(0f, 44f));
        }
    }

    /// <summary>Whatever takes the player away from the water leaves them dry and dressed.</summary>
    internal static void Stop()
    {
        if (Baths.Value is not { } bath)
            return;
        Baths.Value = null;
        if (bath.IsPool)
            return;
        Farmer me = Game1.player;
        me.swimming.Value = false;
        me.changeOutOfSwimSuit();
        if (bath.Phase is Phase.HopIn or Phase.HopOut || bath.IsLeaving)
        {
            me.freezePause = 1;
            me.CanMove = true;
        }
        if (bath.Phase != Phase.Going && me.currentLocation?.NameOrUniqueName == bath.Place)
            me.Position += SwimPlace.CenterOf(bath.Water.Nearest(me.Tile).Dry) - Swimmers.Feet(me);
    }

    internal static void Forget()
    {
        Baths.Value = null;
        SwimPlace.Forget();
        Swimmers.Forget();
    }

    private static Bath Settle(Bath bath)
    {
        bath.Phase = Phase.In;
        bath.WordsAt = Now + Game1.random.Next(12000, 18000);
        bath.SplashAt = Now + Game1.random.Next(22000, 32000);
        return bath;
    }

    private static void Approach(Bath bath, Farmer me)
    {
        if (Now - bath.Since > Patience)
        {
            Stop();
            return;
        }
        if (me.CanMove && !me.UsingTool && Game1.activeClickableMenu == null && Now - bath.Since > 600 && bath.Water.WayIn(me.TilePoint) is { } way)
            StartHop(bath, me, way, isIn: true);
    }

    private static void StartHop(Bath bath, Farmer me, SwimPlace.Way way, bool isIn)
    {
        me.Halt();
        me.faceDirection(isIn ? (way.Out + 2) % 4 : way.Out);
        (bath.Way, bath.Goal, bath.Hop, bath.Phase) = (way, null, 0, isIn ? Phase.HopIn : Phase.HopOut);
        bath.From = me.Position;
        bath.To = me.Position + SwimPlace.CenterOf(isIn ? way.Wet : way.Dry) - Swimmers.Feet(me);
        if (!isIn)
        {
            me.swimming.Value = false;
            Game1.currentLocation.playSound("slosh");
        }
    }

    private static void Fly(Bath bath, Farmer me, GameLocation place)
    {
        me.freezePause = 100;
        float part = Math.Min(1f, ++bath.Hop / (float)Swimmers.HopTicks);
        me.Position = Vector2.Lerp(bath.From, bath.To, part) - new Vector2(0f, MathF.Sin(part * MathF.PI) * 30f);
        if (part < 1f)
            return;
        me.freezePause = 1;
        me.CanMove = true;
        if (bath.Phase == Phase.HopOut)
        {
            Baths.Value = null;
            me.changeOutOfSwimSuit();
            return;
        }
        me.changeIntoSwimsuit();
        me.swimming.Value = true;
        me.swimTimer = 800;
        place.playSound("pullItemFromWater");
        LittleThings.Splash(place, Swimmers.Feet(me));
        Settle(bath);
    }

    private static void Bathe(Bath bath, Farmer me, GameLocation place)
    {
        if (!me.swimming.Value)
        {
            Stop();
            return;
        }
        if (!bath.IsPool)
        {
            // resting in the spa gives the energy back. The sea does not, or nobody would need the spa
            if (!me.isMoving() && me.swimTimer < 300)
                me.swimTimer = 300;
            if (Game1.timeOfDay >= 2540 && !bath.IsLeaving)
                Leave(bath, bath.Water.Nearest(me.Tile, me.TilePoint));
            if (Game1.activeClickableMenu == null)
                Steer(bath, me);
        }
        if (Game1.activeClickableMenu == null && !bath.IsLeaving && bath.Phase == Phase.In)
            Play(bath, me, place);
    }

    private static void Leave(Bath bath, SwimPlace.Way way) => (bath.Way, bath.Goal, bath.IsLeaving, bath.Still) = (way, SwimPlace.CenterOf(way.Wet), true, 0);

    private static void PointTo(Bath bath, Farmer me, Vector2 world)
    {
        Point tile = SwimPlace.TileOf(world);
        if (bath.Water.IsWater(tile))
        {
            (bath.Goal, bath.Still) = (world, 0);
            return;
        }
        Vector2 touched = tile.ToVector2();
        SwimPlace.Way way = bath.Water.Nearest(touched, me.TilePoint);
        float far = Vector2.Distance(way.Dry.ToVector2(), touched);
        if (far > 3.5f && Game1.currentLocation.isWaterTile(tile.X, tile.Y))
        {
            // out at sea, farther than anybody swims: only as far as one can go that way
            for (float part = 0f; part < 1f; part += 0.04f)
            {
                Point near = Vector2.Lerp(touched, me.Tile, part).ToPoint();
                if (!bath.Water.IsWater(near))
                    continue;
                (bath.Goal, bath.Still) = (SwimPlace.CenterOf(near), 0);
                return;
            }
            return;
        }
        if (far < 14f)
            Leave(bath, way);
    }

    /// <summary>Getting out by swimming against the shore, and going alone to where a finger has touched.</summary>
    private static void Steer(Bath bath, Farmer me)
    {
        if (bath.Goal is { } goal)
        {
            bath.Still++;
            if (bath.IsLeaving)
                me.freezePause = 60;
            else if (bath.Still < 12)
                return;
            else if (me.isMoving())
            {
                // the game has already understood the finger, or the player has changed their mind
                bath.Goal = null;
                return;
            }
            if (bath.Still < 600 && Swimmers.Swim(me, bath.Water, goal, 2.6f))
                return;
            bath.Goal = null;
            if (bath.IsLeaving)
                StartHop(bath, me, bath.Way, isIn: false);
            return;
        }
        if (bath.Water.WayOut(me.TilePoint, me.movementDirections) is not { } way)
        {
            bath.Pushing = 0;
            return;
        }
        if (++bath.Pushing > 14)
            StartHop(bath, me, way, isIn: false);
    }

    private static void Play(Bath bath, Farmer me, GameLocation place)
    {
        Vector2 mine = Swimmers.Feet(me);
        if (bath.Answers is { } friend)
        {
            if (Now < bath.AnswerAt)
                return;
            bath.Answers = null;
            if (!friend.swimming.Value || Vector2.Distance(Swimmers.Feet(friend), mine) > 6f * 64f)
                return;
            friend.faceGeneralDirection(me.Position);
            Swimmers.Say(friend, "splash", 4);
            Splash(place, Swimmers.Feet(friend), mine - new Vector2(0f, 20f), null);
            bath.SplashAt = Now + Game1.random.Next(20000, 32000);
            return;
        }
        if (Now < bath.WordsAt && Now < bath.SplashAt || Swimmers.Nearest(place, mine, 4.5f) is not { } near)
            return;
        if (Now >= bath.SplashAt)
        {
            bath.SplashAt = Now + Game1.random.Next(24000, 38000);
            bath.WordsAt = Math.Max(bath.WordsAt, Now + 7000);
            near.faceGeneralDirection(me.Position);
            Swimmers.Say(near, "first", 2);
            Splash(place, Swimmers.Feet(near), mine - new Vector2(0f, 20f), null);
            return;
        }
        bath.WordsAt = Now + Game1.random.Next(20000, 30000);
        Swimmers.Say(near, bath.IsPool ? "pool" : "talk", bath.IsPool ? 3 : 4);
    }

    private static Vector2 Ahead(int direction) => direction switch { 0 => new(0f, -1f), 1 => new(1f, 0f), 2 => new(0f, 1f), _ => new(-1f, 0f) };

    private static void Splash(GameLocation place, Vector2 from, Vector2 at, NPC? who)
    {
        Vector2 start = from - new Vector2(0f, 26f);
        for (int i = 0; i < 7; i++)
        {
            LittleThings.Throw(place, Little.Bubble, start, at + new Vector2(Game1.random.Next(-30, 31), Game1.random.Next(-26, 11)),
                18 + i * 2, 34f + i * 9f, 1.2f + i % 3 * 0.5f);
        }
        place.playSound("waterSlosh");
        DelayedAction.functionAfterDelay(() =>
        {
            LittleThings.Splash(place, at + new Vector2(0f, 20f), 3f);
            who?.shake(300);
        }, 320);
    }

    private static void Ripple(SpriteBatch b, Vector2 at)
    {
        if (_shadow == null || _shadow.IsDisposed)
            _shadow = Game1.content.Load<Texture2D>("LooseSprites\\swimShadow");
        int frame = (int)(Now / 70.0) % Math.Max(1, _shadow.Width / 16);
        b.Draw(_shadow, Game1.GlobalToLocal(Game1.viewport, at), new Rectangle(frame * 16, 0, 16, 16), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.00001f);
    }
}
