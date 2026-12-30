using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Swim;

/// <summary>
/// Whoever follows the player goes into the water too, in the pool of the spa and in the sea: walks to the edge, jumps in,
/// swims close by and comes out when the player does. Whoever has no swimsuit waits at the edge.
/// </summary>
internal static class Swimmers
{
    internal const int HopTicks = 26;

    private sealed class Swimmer
    {
        internal SwimPlace.Way? Way;
        internal Vector2 From, To;
        internal int Hop, Stuck;
        internal bool IsHopping, IsGoingIn, IsComing, HasSaidNo;
    }

    private static readonly Dictionary<string, Swimmer> All = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> Last = new(StringComparer.Ordinal);
    private static double _quietUntil;

    internal static double Now => Game1.currentGameTime.TotalGameTime.TotalMilliseconds;

    internal static void Forget()
    {
        All.Clear();
        Last.Clear();
        _quietUntil = 0;
    }

    /// <summary>The neighbors with beach clothes, and the children of the family, who go in with what they wear.</summary>
    internal static bool CanSwim(NPC who) => who.shouldWearIslandAttire.Value || who.Name.StartsWith("VB_Child_", StringComparison.Ordinal);

    internal static Vector2 Feet(Character who) => who.GetBoundingBox().Center.ToVector2();

    /// <summary>Who swims in this place with the player, nearest to <paramref name="world"/> and not further than <paramref name="reach"/> tiles.</summary>
    internal static NPC? Nearest(GameLocation place, Vector2 world, float reach)
    {
        NPC? best = null;
        float least = reach * 64f;
        foreach (NPC who in place.characters)
        {
            if (!who.swimming.Value || !NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out _))
                continue;
            float far = Vector2.Distance(Feet(who) - new Vector2(0f, 24f), world);
            if (far < least)
                (best, least) = (who, far);
        }
        return best;
    }

    /// <summary>One of the phrases of this moment, never the same twice in a row, and never two people at once.</summary>
    internal static void Say(NPC who, string what, int many)
    {
        double now = Now;
        if (now < _quietUntil && _quietUntil - now < 10000)
            return;
        int pick = many == 1 ? 0 : Game1.random.Next(many);
        if (many > 1 && Last.TryGetValue(what, out int old) && old == pick)
            pick = (pick + 1) % many;
        Last[what] = pick;
        _quietUntil = now + 2800;
        ModEntry.ConversationBridge.ShowCompanionBubble(who, I18n.Get("swim." + what + "." + (pick + 1)), 3800);
    }

    /// <summary>The turn of one companion. True while the water has them busy.</summary>
    internal static bool Tick(NpcJob job, NPC who, Farmer owner, ulong now)
    {
        GameLocation? place = who.currentLocation;
        Swimmer? one = null;
        if (All.Count > 0)
            All.TryGetValue(who.Name, out one);
        bool isIn = owner.swimming.Value, isCalled = owner.IsLocalPlayer && SeaBath.IsGoing;
        if (place == null || !ReferenceEquals(place, owner.currentLocation)
            || !isIn && !isCalled && !who.swimming.Value && one is not { IsHopping: true }
            || SwimPlace.Of(place) is not { } water)
        {
            if (one != null)
                All.Remove(who.Name);
            return false;
        }

        if (one == null)
            All[who.Name] = one = new Swimmer();
        if (one.IsHopping)
            Hop(one, who, place);
        else if (!who.swimming.Value)
            GoIn(job, one, who, owner, place, water, isIn, now);
        else if (isIn)
            Follow(one, who, owner, place, water, now);
        else
            GoOut(one, who, owner, place, water);
        return true;
    }

    /// <summary>One stroke towards a point. It slides along whatever is in the way, and goes around it when that is not enough.</summary>
    internal static bool Swim(Character who, SwimPlace water, Vector2 goal, float speed)
    {
        Vector2 feet = Feet(who), gap = goal - feet;
        float far = gap.Length();
        if (far < 3f)
            return false;
        Vector2 step = gap / far * Math.Min(speed, far);
        if (!Fits(feet + step))
        {
            Vector2 side = new(Math.Sign(gap.X) * speed, 0f), along = new(0f, Math.Sign(gap.Y) * speed);
            if (Math.Abs(gap.X) > 8f && Fits(feet + side))
                step = side;
            else if (Math.Abs(gap.Y) > 8f && Fits(feet + along))
                step = along;
            else
            {
                Vector2 next = SwimPlace.CenterOf(water.Next(SwimPlace.TileOf(feet), SwimPlace.TileOf(goal))) - feet;
                if (next.LengthSquared() < 4f)
                    return false;
                step = Vector2.Normalize(next) * speed;
            }
        }
        who.Position += step;
        who.faceDirection(Math.Abs(step.X) > Math.Abs(step.Y) ? step.X > 0f ? 1 : 3 : step.Y > 0f ? 2 : 0);
        if (who is NPC)
            who.animateInFacingDirection(Game1.currentGameTime);
        return true;

        bool Fits(Vector2 at) => water.IsWater(SwimPlace.TileOf(at));
    }

    /// <summary>How somebody is seen in the water: down to the shoulders, going up and down with the waves.</summary>
    internal static bool Draw(SpriteBatch b, NPC who)
    {
        if (who.Sprite is not { Texture: { IsDisposed: false } texture } sprite || sprite.SourceRect.Height < 28)
            return false;
        if (!Utility.isOnScreen(who.Position, 128))
            return true;
        Rectangle source = sprite.SourceRect;
        float bob = MathF.Cos((float)(Now / 2000.0)) * 4f, depth = Math.Max(0f, who.StandingPixel.Y / 10000f);
        int rows = (int)(source.Height * 0.66f) - (int)(bob / 4f);
        Vector2 foot = who.getLocalPosition(Game1.viewport) + new Vector2(32f + (who.shakeTimer > 0 ? Game1.random.Next(-1, 2) * 2f : 0f), 56f - bob);
        b.Draw(texture, foot, new Rectangle(source.X, source.Y, source.Width, rows), Color.White, 0f, new Vector2(source.Width / 2f, rows), 4f, who.flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);
        b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X - source.Width * 2f + 8f + bob), (int)foot.Y, source.Width * 4 - 16 - (int)(bob * 2f), 4), null, Color.White * 0.75f, 0f, Vector2.Zero, SpriteEffects.None, depth + 0.0001f);
        if (who.IsEmoting)
        {
            int at = who.CurrentEmoteIndex * 16, wide = Game1.emoteSpriteSheet.Width;
            b.Draw(Game1.emoteSpriteSheet, foot - new Vector2(32f, rows * 4f + 60f), new Rectangle(at % wide, at / wide * 16, 16, 16), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth + 0.0002f);
        }
        return true;
    }

    private static void GoIn(NpcJob job, Swimmer one, NPC who, Farmer owner, GameLocation place, SwimPlace water, bool isIn, ulong now)
    {
        // the one chosen while the player was still on the sand may be on the other side of a pier
        if (isIn && one.Way is { } chosen && !water.IsSamePool(chosen.Wet, owner.TilePoint))
            one.Way = null;
        one.Way ??= isIn ? water.Nearest((owner.Tile * 2f + who.Tile) / 3f, owner.TilePoint) : water.Nearest(who.Tile);
        Point dry = one.Way.Value.Dry;
        if (Math.Max(Math.Abs(who.TilePoint.X - dry.X), Math.Abs(who.TilePoint.Y - dry.Y)) > 1)
        {
            // whoever has not found the way in a quarter of a minute is not going to find it
            if (++one.Stuck > 900)
            {
                who.Position = dry.ToVector2() * 64f;
                return;
            }
            NpcActionExecutor.HumanNavigateToTarget(job, who, place, dry, now, arrivalChebyshev: 0, maxStuckTicks: 240, tickStep: 1);
            who.animateInFacingDirection(Game1.currentGameTime);
            return;
        }

        who.Halt();
        who.faceGeneralDirection(owner.Position);
        if (!isIn)
            return;
        if (!CanSwim(who))
        {
            if (!one.HasSaidNo)
                Say(who, "wait", 1);
            one.HasSaidNo = true;
            return;
        }
        (one.From, one.To, one.Hop, one.IsHopping, one.IsGoingIn) = (who.Position, one.Way.Value.Wet.ToVector2() * 64f, 0, true, true);
    }

    private static void Hop(Swimmer one, NPC who, GameLocation place)
    {
        float part = Math.Min(1f, ++one.Hop / (float)HopTicks);
        who.Position = Vector2.Lerp(one.From, one.To, part) - new Vector2(0f, MathF.Sin(part * MathF.PI) * 30f);
        if (part < 1f)
            return;
        (one.IsHopping, one.Way, one.Stuck, one.IsComing) = (false, null, 0, false);
        bool isSea = !SwimPlace.IsPool(place);
        if (one.IsGoingIn)
        {
            who.swimming.Value = true;
            place.playSound("dropItemInWater");
            LittleThings.Splash(place, who.Position + new Vector2(32f, 44f));
            if (isSea)
                Say(who, "in", 3);
            return;
        }
        All.Remove(who.Name);
        if (isSea)
            Say(who, "out", 3);
    }

    private static void Follow(Swimmer one, NPC who, Farmer owner, GameLocation place, SwimPlace water, ulong now)
    {
        (one.Way, one.Stuck) = (null, 0);
        Vector2 mine = Feet(who), theirs = Feet(owner);
        float far = Vector2.Distance(mine, theirs);
        if (far > 2.7f * 64f)
            one.IsComing = true;
        else if (far < 1.7f * 64f)
            one.IsComing = false;

        bool isSwimming = one.IsComing ? Swim(who, water, theirs, 2.3f)
            : far < 0.9f * 64f ? Swim(who, water, mine + Away(mine, theirs, far), 1.4f)
            : MakeRoom(who, place, water, mine);
        if (!isSwimming && now % 12 == 0)
        {
            who.Halt();
            who.faceGeneralDirection(owner.Position);
        }
        if (now % 40 == 0)
        {
            LittleThings.Let(place, LittleThings.Make(Little.Ring, who.Position + new Vector2(32f, 44f), Color.White * 0.7f, 1f,
                depth: Math.Clamp((who.Position.Y + 40f) / 10000f, 0.0001f, 0.99f)));
        }
    }

    private static Vector2 Away(Vector2 mine, Vector2 theirs, float far) => far < 1f ? new Vector2(64f, 0f) : (mine - theirs) / far * 64f;

    /// <summary>Two friends do not float in the same spot.</summary>
    private static bool MakeRoom(NPC who, GameLocation place, SwimPlace water, Vector2 mine)
    {
        foreach (NPC other in place.characters)
        {
            if (ReferenceEquals(other, who) || !other.swimming.Value)
                continue;
            Vector2 theirs = Feet(other);
            float far = Vector2.Distance(mine, theirs);
            if (far < 60f)
                return Swim(who, water, mine + (far < 1f ? new Vector2(string.CompareOrdinal(who.Name, other.Name) * 64f, 0f) : Away(mine, theirs, far)), 1.2f);
        }
        return false;
    }

    private static void GoOut(Swimmer one, NPC who, Farmer owner, GameLocation place, SwimPlace water)
    {
        one.Way ??= water.Nearest(owner.Tile, who.TilePoint);
        SwimPlace.Way way = one.Way.Value;
        if (++one.Stuck < 900 && Swim(who, water, SwimPlace.CenterOf(way.Wet), 2.5f))
            return;
        who.swimming.Value = false;
        who.drawOffset = Vector2.Zero;
        who.faceDirection(way.Out);
        place.playSound("waterSlosh");
        (one.From, one.To, one.Hop, one.IsHopping, one.IsGoingIn) = (way.Wet.ToVector2() * 64f, way.Dry.ToVector2() * 64f, 0, true, false);
    }
}
