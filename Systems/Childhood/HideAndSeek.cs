using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// Hide and seek at home, behind the furniture that the player really has. The player covers their eyes and counts to three; then
/// a bit of hair can be seen behind something, if one looks closely.
/// </summary>
internal static class HideAndSeek
{
    private const int Rounds = 3;
    private const double CountMs = 3300, FoundMs = 2100, LaughsEvery = 13000;

    private enum Phase { Count, Seek, Found }

    /// <param name="Side">-1 to be seen on the left, 1 on the right.</param>
    private sealed record Spot(Furniture Thing, int Side)
    {
        internal Rectangle Box => Thing.GetBoundingBox();
        internal Rectangle Seen => new(Box.X - 20, Box.Bottom - 132, Box.Width + 40, 140);
        internal Vector2 Feet => new(Side < 0 ? Box.Left + 4f : Box.Right - 4f, Box.Bottom - 22f);
        internal Point Beside => new(Side < 0 ? Box.Left / 64 - 1 : Box.Right / 64, Box.Bottom / 64 - 1);
    }

    private sealed class Game
    {
        public Kid Kid = null!;
        public FarmHouse House = null!;
        public KidPuppet Body = null!;
        public List<Spot> Spots = null!;
        public Spot? Now;
        public Phase Phase;
        public double Since, LaughsAt;
        public int Round, Counted;
    }

    private static readonly PerScreen<Game?> Games = new();

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool IsOn => Games.Value != null;

    internal static bool Plays(string id) => Games.Value?.Kid.Id == id;

    internal static void Forget() => Games.ResetAllScreens();

    // ------------------------------------------------------------------ where they can hide
    private static List<Spot> SpotsIn(FarmHouse house)
    {
        var spots = new List<Spot>();
        foreach (Furniture thing in house.furniture)
        {
            // sofas, dressers, tables, bookcases, plants, beds and the like; never what hangs or lies flat
            if (thing.furniture_type.Value is not (2 or 3 or 4 or 5 or 8 or 9 or 10 or 11 or 15) || thing.isPassable() || thing.sourceRect.Height < 32)
                continue;
            foreach (int side in new[] { -1, 1 })
            {
                var spot = new Spot(thing, side);
                if (!KidPuppet.IsFree(house, spot.Beside))
                    continue;
                spots.Add(spot);
                break;
            }
        }
        return spots;
    }

    // ------------------------------------------------------------------ the game
    internal static void Start(Kid kid)
    {
        Farmer me = Game1.player;
        if (Game1.currentLocation is not FarmHouse house)
            return;
        List<Spot> spots = SpotsIn(house);
        if (spots.Count < 3)
        {
            Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hide.nowhere", kid.Words(me)), HUDMessage.error_type));
            return;
        }
        Stop();
        Shoulders.Stop(isTold: false);
        if (kid.Own is { } child)
            KidCurtain.Hide(child, true);
        Games.Value = new Game { Kid = kid, House = house, Body = new KidPuppet(kid, house, me.TilePoint), Spots = spots };
        Grandchildren.LookAgain();
        Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hide.start", kid.Words(me)), HUDMessage.newQuest_type) { timeLeft = 6000f });
        Next(Games.Value);
    }

    private static void Next(Game game)
    {
        game.Round++;
        (game.Phase, game.Since, game.Counted) = (Phase.Count, Now, 0);
        game.Now = game.Spots.Where(spot => spot != game.Now).OrderBy(_ => Game1.random.Next()).First();
        game.Body.Position = game.Now.Feet - new Vector2(32f, 58f);
        Farmer me = Game1.player;
        me.Halt();
        me.freezePause = (int)CountMs;
    }

    internal static void Stop()
    {
        if (Games.Value is not { } game)
            return;
        Games.Value = null;
        if (game.Kid.Own is { } child)
        {
            if (Context.IsMainPlayer && game.Phase == Phase.Found && game.Now is { } spot)
                child.setTilePosition(spot.Beside);
            KidCurtain.Hide(child, false);
        }
        Grandchildren.LookAgain();
    }

    internal static void Tick()
    {
        if (Games.Value is not { } game)
            return;
        if (!ReferenceEquals(Game1.currentLocation, game.House) || Game1.eventUp || Game1.timeOfDay >= 2400 || !game.House.furniture.Contains(game.Now!.Thing))
        {
            Stop();
            return;
        }
        game.Body.Breathe(Game1.currentGameTime);
        double since = Now - game.Since;
        switch (game.Phase)
        {
            case Phase.Count:
                int count = Math.Min(3, (int)(since / (CountMs / 3)) + 1);
                if (count > game.Counted)
                {
                    game.Counted = count;
                    Game1.playSound(count % 2 == 0 ? "sandyStep" : "smallSelect");
                }
                if (since < CountMs)
                    return;
                (game.Phase, game.Since, game.LaughsAt) = (Phase.Seek, Now, Now + LaughsEvery * (0.6 + 0.4 * game.Round));
                Game1.playSound("whistle");
                break;
            case Phase.Seek when Now > game.LaughsAt && Game1.activeClickableMenu == null:
                // when it takes long, a giggle gives them away
                game.LaughsAt = Now + LaughsEvery;
                game.Body.Say(I18n.Get("child.hide.laugh"), 1500);
                break;
            case Phase.Found when since > FoundMs:
                if (game.Round < Rounds)
                {
                    Next(game);
                    return;
                }
                Kid kid = game.Kid;
                kid.Live(ChildAlbum.Hide);
                Shoulders.Befriend(kid, 25);
                Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hide.end", kid.Words(Game1.player)), HUDMessage.newQuest_type) { timeLeft = 6000f });
                Game1.playSound("yoba");
                Stop();
                break;
        }
    }

    // ------------------------------------------------------------------ looking behind things
    internal static bool IsUnder(Vector2 world) => Games.Value is { Phase: Phase.Seek } game && game.Spots.Any(spot => spot.Seen.Contains(world));

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (Games.Value is not { Phase: Phase.Seek } game)
            return false;
        Vector2 at = isMouse ? world : tile * 64f + new Vector2(32f);
        // whatever is closest to the hand
        Spot? touched = game.Spots.Where(spot => spot.Seen.Contains(at)).OrderBy(spot => spot == game.Now && Math.Abs(spot.Feet.X - at.X) < 40f ? -1f : Vector2.Distance(spot.Box.Center.ToVector2(), at)).FirstOrDefault();
        if (touched == null)
            return false;
        Farmer me = Game1.player;
        Rectangle near = touched.Box;
        near.Inflate(150, 150);
        if (!near.Contains(me.StandingPixel))
        {
            // with a finger one gets closer by touching it: the game walks there
            if (PhoneScreen.IsTouch)
                return false;
            Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hide.closer"), HUDMessage.error_type) { timeLeft = 2500f });
            return true;
        }
        me.faceGeneralDirection(touched.Box.Center.ToVector2());
        if (touched != game.Now)
        {
            Game1.playSound("woodyStep");
            game.LaughsAt = Math.Min(game.LaughsAt, Now + 1200);
            return true;
        }
        (game.Phase, game.Since) = (Phase.Found, Now);
        game.Body.Position = touched.Beside.ToVector2() * 64f;
        game.Body.Cheer((int)FoundMs);
        game.Body.Say(I18n.Get("child.hide.found.v" + game.Round, game.Kid.Words(me)), (int)FoundMs);
        Game1.playSound("dwop");
        Game1.playSound("give_gift");
        return true;
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b)
    {
        if (Games.Value is not { Phase: not Phase.Count, Now: { } spot } game)
            return;
        if (game.Phase == Phase.Found)
        {
            Grandchildren.Draw(b, game.Body);
            return;
        }
        // now and then they lean out a little more, to see whether somebody is coming
        float lean = MathF.Max(0f, MathF.Sin((float)Now / 1400f)) * 7f * spot.Side;
        Vector2 feet = Game1.GlobalToLocal(Game1.viewport, spot.Feet + new Vector2(lean, 0f));
        game.Kid.Look.Draw(b, feet, 2, 0, 4f, 1f, Now, layer: (spot.Box.Bottom - 8) / 10000f - 3E-05f);
    }

    internal static void DrawAbove(SpriteBatch b)
    {
        if (Games.Value is not { } game)
            return;
        if (game.Phase != Phase.Count)
        {
            game.Body.drawAboveAlwaysFrontLayer(b);
            return;
        }
        // eyes covered
        double since = Now - game.Since;
        float shut = (float)Math.Clamp(Math.Min(since / 260, (CountMs - since) / 260), 0, 1);
        xTile.Dimensions.Rectangle view = Game1.viewport;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, view.Width, view.Height), new Color(18, 12, 30) * (0.96f * shut));
        if (shut > 0.7f)
            SpriteText.drawStringHorizontallyCenteredAt(b, game.Counted + "...", view.Width / 2, view.Height / 2 - 40, color: Color.White);
    }
}
