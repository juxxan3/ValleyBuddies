using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.HatFriend.Feasts;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>The days on which she does not give a party, only something small: a costume, a candle, eggs in the grass, a visit.</summary>
internal static partial class HatFriendModule
{
    private const int ManyEggs = 6;

    private static IEnumerator SmallDay(Here here)
    {
        RealDay day = here.Real;
        Feast feast = day.What;
        yield return Approach(here);
        // it is told once: whoever goes away in the middle does not hear it twice
        Remember(here, day.Key);
        yield return feast switch
        {
            Feast.Halloween => Halloween(here),
            Feast.Candle => LightCandle(here),
            Feast.Easter => HideEggs(here),
            Feast.Valley => ValleyDay(here),
            Feast.Friends => FriendsDay(here),
            Feast.Animals => BowsForAll(here),
            Feast.Fools => Prank(here),
            _ => ParentsDay(here, feast)
        };
    }

    private static object MyName => new { playerName = Game1.player.Name };

    // ------------------------------------------------------------------ 31 October
    private static IEnumerator Halloween(Here here)
    {
        HatBody one = here.Body!;
        // in clouds, and not in a box: her costume has to be seen
        one.Look.Wear("big", "laugh", "raised");
        foreach (string key in new[] { "halloween.1", "halloween.2" })
        {
            string words = F(key);
            Speak(here, words);
            yield return HatWords.TimeFor(words) + 400.0;
            one.Look.Wear("wink", "side");
        }
        one.Look.Arms = null;
        yield return Asked(here, F("halloween.ask"), new[] { ("cloud_treat", F("halloween.treat")), ("cloud_trick", F("halloween.trick")) });
        if (here.Answer == "cloud_trick")
        {
            yield return Land(here);
            one.Look.Wear("sly", "side");
            yield return 600.0;
            yield return Squeeze(here, 0.8f, 1.2f, 240);
            PuffOut(one);
            (one.Look.Shape, one.Look.HasHat) = ("pumpkin", false);
            Sound("ghost", one, 0.7f);
            Speak(here, F("halloween.boo"));
            for (double born = here.Clock; here.Clock - born < 3400;)
            {
                float t = (float)(here.Clock - born), size = 1f + 0.28f * MathF.Min(1f, t / 300f);
                one.Press = new Vector2(size + MathF.Sin(t / 90f) * 0.04f, size - MathF.Sin(t / 90f) * 0.04f);
                yield return null;
            }
            one.Press = Vector2.One;
            PuffOut(one);
            (one.Look.Shape, one.Look.HasHat) = (null, true);
            one.Look.Wear("happy", "laugh");
            yield return Boxed(here, (F("halloween.scared"), Glad));
        }
        yield return Present(here, ItemRegistry.Create("(O)612", 3), F("gift.halloween"), GiftDone);
    }

    // ------------------------------------------------------------------ 2 November
    private static IEnumerator LightCandle(Here here)
    {
        HatBody one = here.Body!;
        one.Look.Wear("half", "smile");
        yield return Boxed(here, (F("candle.1"), Calm));
        yield return PutCandle(here);
        yield return Boxed(here, (F("candle.2"), Calm), (F("candle.3"), Fond));
    }

    /// <summary>Beside the door of the house, until the farmer goes to sleep.</summary>
    private static IEnumerator PutCandle(Here here)
    {
        HatBody one = here.Body!;
        if (one.currentLocation is not Farm farm)
            yield break;
        Vector2 spot = GroundOf(DoorOutside(farm) + new Point(2, 0));
        if (Vector2.Distance(spot, Feet(Game1.player)) > 900f)
            spot = SpotNear(farm, Feet(Game1.player), 1.4f, 2.4f);
        yield return Fly(here, spot + new Vector2(0f, -8f), 60f, 5f);
        one.Look.Wear("half", "o", "carry");
        yield return 500.0;
        here.Real.Candle = spot;
        Sound("fireball", one, 0.4f);
        one.Look.Wear("half", "smile");
        yield return 900.0;
        yield return Fly(here, SpotNear(farm, Feet(Game1.player), 1.7f, 2.5f), 20f, 4f, keepsFace: true);
    }

    private static void DrawCandle(SpriteBatch b, Here here)
    {
        if (here.Real.Candle is not { } spot || !Utility.isOnScreen(spot, 200))
            return;
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, spot);
        float layer = Math.Max(0.0002f, (spot.Y - 8f) / 10000f);
        b.Draw(Game1.shadowTexture, at + new Vector2(0f, 2f), null, Color.White * 0.8f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), 3.4f, SpriteEffects.None, layer - 1E-05f);
        PaintCandle(b, at, here.Clock, layer, Color.White);
    }

    private static void PaintCandle(SpriteBatch b, Vector2 at, double clock, float layer, Color light)
    {
        float lick = MathF.Sin((float)clock * 0.011f);
        void Dot(float x, float y, float w, float h, Color tone, float over, bool isFlame = false) => b.Draw(Game1.staminaRect, new Rectangle((int)(at.X + x * 4f), (int)(at.Y + y * 4f), (int)(w * 4f), (int)(h * 4f)), null, isFlame ? tone : new Color(tone.R * light.R / 255, tone.G * light.G / 255, tone.B * light.B / 255), 0f, Vector2.Zero, SpriteEffects.None, layer + over);
        Dot(-6f, -3f, 12f, 3f, new Color(120, 72, 40), 1E-06f);
        Dot(-5f, -4f, 10f, 2f, new Color(216, 170, 84), 2E-06f);
        Dot(-3f, -15f, 6f, 12f, new Color(124, 92, 96), 3E-06f);
        Dot(-2f, -14f, 4f, 11f, new Color(255, 246, 226), 4E-06f);
        Dot(1f, -14f, 1f, 11f, new Color(230, 208, 196), 5E-06f);
        Dot(-1f, -19f, 2f, 4f, new Color(255, 164, 62), 6E-06f, true);
        Dot(lick > 0f ? 0f : -1f, -21f, 1f, 3f, new Color(255, 212, 100), 7E-06f, true);
        Dot(-0.5f, -17f, 1f, 2f, new Color(255, 250, 220), 8E-06f, true);
    }

    /// <summary>Its light, that the night does not darken.</summary>
    private static void DrawCandleLight(SpriteBatch b, Here here)
    {
        if (here.Real.Candle is not { } spot || !Utility.isOnScreen(spot, 300))
            return;
        bool isDark = Game1.timeOfDay >= Game1.getStartingToGetDarkTime(Game1.currentLocation) || Game1.isRaining;
        float beat = 1f + 0.05f * MathF.Sin((float)here.Clock * 0.007f);
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, spot);
        DuoInk.Soft(b, at - new Vector2(0f, 68f), (isDark ? 420f : 130f) * beat, (isDark ? 340f : 110f) * beat, new Color(255, 190, 100), isDark ? 0.42f : 0.26f);
        if (!isDark)
            return;
        // the candle is lit by itself, unless somebody stands in front of it
        var stick = new Rectangle((int)spot.X - 28, (int)spot.Y - 88, 56, 92);
        bool IsHidden(Vector2 feet, int wide, int tall) => feet.Y > spot.Y && new Rectangle((int)feet.X - wide / 2, (int)feet.Y - tall, wide, tall).Intersects(stick);
        if (Game1.currentLocation.farmers.Any(who => IsHidden(Feet(who), 64, 124)) || here.Body is { IsHidden: false } one && one.Ground.Y > spot.Y && one.Area.Intersects(stick))
            return;
        PaintCandle(b, at, here.Clock, 0.9f, new Color(255, 226, 184));
        DuoInk.Soft(b, at - new Vector2(0f, 70f), 96f * beat, 96f * beat, new Color(255, 206, 120), 0.5f);
    }

    // ------------------------------------------------------------------ Easter
    private static IEnumerator HideEggs(Here here)
    {
        HatBody one = here.Body!;
        RealDay day = here.Real;
        GameLocation place = one.currentLocation;
        yield return Boxed(here, (F("easter.1"), Winks));
        day.Eggs.Clear();
        day.Found = 0;
        // on free squares that can be reached on foot, not all of them in the same corner
        HashSet<Point> road = Reached(place, Game1.player.TilePoint, 1500);
        var squares = road.Where(tile => !IsCovered(place, tile)).OrderBy(static _ => Game1.random.Next()).ToList();
        foreach (Point tile in squares)
        {
            Vector2 at = GroundOf(tile);
            if (Vector2.Distance(at, Feet(Game1.player)) > 330f && day.Eggs.All(egg => Vector2.Distance(egg.At, at) > 420f))
                day.Eggs.Add((at, day.Eggs.Count));
            if (day.Eggs.Count == ManyEggs)
                break;
        }
        foreach (Point tile in squares)
        {
            if (day.Eggs.Count >= ManyEggs)
                break;
            if (day.Eggs.All(egg => Vector2.Distance(egg.At, GroundOf(tile)) > 100f))
                day.Eggs.Add((GroundOf(tile), day.Eggs.Count));
        }
        if (day.Eggs.Count == 0)
            yield break;
        one.Look.Wear("happy", "laugh", "wave0");
        Speak(here, F("easter.2", new { count = day.Eggs.Count }));
        yield return Waves(here, 2400);
    }

    /// <summary>The squares that a farmer can walk to from here.</summary>
    private static HashSet<Point> Reached(GameLocation place, Point from, int most)
    {
        var seen = new HashSet<Point> { from };
        var next = new Queue<Point>(seen);
        while (next.Count > 0 && seen.Count < most)
        {
            Point tile = next.Dequeue();
            foreach (Point step in new[] { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) })
            {
                Point to = tile + step;
                if (!seen.Contains(to) && IsOnMap(place, GroundOf(to)) && KidPuppet.IsFree(place, to))
                {
                    seen.Add(to);
                    next.Enqueue(to);
                }
            }
        }
        seen.Remove(from);
        return seen;
    }

    private static void FindEggs(Here here, GameLocation place)
    {
        RealDay day = here.Real;
        if (day.Eggs.Count == 0 || !Moment.IsFree)
            return;
        Vector2 me = Feet(Game1.player);
        int at = day.Eggs.FindIndex(egg => Vector2.Distance(egg.At, me) < 62f);
        if (at < 0)
            return;
        (Vector2 spot, _) = day.Eggs[at];
        day.Eggs.RemoveAt(at);
        day.Found++;
        Sky.SkyTune.Sing(day.Found * 2 - 2, 0.8f);
        Scatter(place, () => LittleThings.Confetti(place, spot - new Vector2(0f, 40f), 12));
        int all = day.Found + day.Eggs.Count;
        if (day.Count != null)
            Game1.hudMessages.Remove(day.Count);
        Game1.addHUDMessage(day.Count = new HUDMessage(F("easter.found", new { count = day.Found, total = all }), HUDMessage.newQuest_type) { timeLeft = 2600f });
        if (day.Eggs.Count == 0 && here.Body != null && here.Doing is not ("talk" or "guess" or "feast"))
            Begin(here, "feast", AllEggs(here));
    }

    private static IEnumerator AllEggs(Here here)
    {
        yield return Approach(here);
        here.Body!.Look.Wear("happy", "laugh", "raised");
        yield return Hop(here, 2, 34f);
        yield return Present(here, ItemRegistry.Create("(H)4"), F("gift.easter"), GiftDone);
    }

    private static void DrawEggs(SpriteBatch b, Here here)
    {
        Texture2D? art = null;
        foreach ((Vector2 at, int which) in here.Real.Eggs)
        {
            if (!Utility.isOnScreen(at, 80))
                continue;
            art ??= WardrobeModule.Art("assets/clouds/party_bits.png");
            Vector2 on = Game1.GlobalToLocal(Game1.viewport, at);
            // now and then one of them moves, as if somebody were inside
            float beat = (float)((here.Clock + which * 900) % 5200), turn = beat < 700f ? MathF.Sin(beat / 700f * MathF.PI * 4f) * 0.16f : 0f, layer = Math.Max(0.0002f, (at.Y - 12f) / 10000f);
            b.Draw(Game1.shadowTexture, on + new Vector2(0f, 2f), null, Color.White * 0.8f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), 2.6f, SpriteEffects.None, layer - 1E-05f);
            b.Draw(art, on + new Vector2(0f, 4f), new Rectangle(184 + 14 * (which % 6), 240, 13, 16), Color.White, turn, new Vector2(6.5f, 16f), 3f, SpriteEffects.None, layer);
        }
    }

    // ------------------------------------------------------------------ 26 February
    private static IEnumerator ValleyDay(Here here)
    {
        yield return Boxed(here, (F("valley.1"), Glad), (F("valley.2"), Plain), (F("valley.3", new { years = RealDays.ValleyYears }), Fond));
        yield return Present(here, ItemRegistry.Create("(O)472", 15), F("gift.valley"), GiftDone);
    }

    // ------------------------------------------------------------------ 4 October
    private static IEnumerator BowsForAll(Here here)
    {
        HatBody one = here.Body!;
        bool hasAnyone = AnimalsOf(one.currentLocation).Any() || Game1.getFarm() is { } farm && (farm.getAllFarmAnimals().Count > 0 || Game1.player.hasPet());
        here.Real.HasBows = true;
        PuffOut(one);
        yield return Boxed(here, (F("animals.1"), Glad), (F(hasAnyone ? "animals.2" : "animals.none"), Winks));
        if (hasAnyone)
            yield return Boxed(here, (F("animals.3", MyName), Fond));
    }

    private static IEnumerable<Character> AnimalsOf(GameLocation place) => place.animals.Values.Cast<Character>().Concat(place.characters.OfType<Pet>()).Concat(place.characters.OfType<Horse>()).Concat(Game1.player.mount is { } mount ? new[] { mount } : Array.Empty<Character>());

    /// <summary>On the head of each animal that is seen here.</summary>
    private static void DrawBows(SpriteBatch b, Here here, GameLocation place)
    {
        Texture2D art = WardrobeModule.Art("assets/clouds/party_bits.png");
        int i = 0;
        foreach (Character animal in AnimalsOf(place))
        {
            i++;
            if (animal is NPC { IsInvisible: true } || animal.Sprite?.Texture is not { IsDisposed: false } sheet || !Utility.isOnScreen(animal.Position, 160))
                continue;
            Rectangle piece = animal.Sprite.SourceRect, body = animal.GetBoundingBox();
            bool isOfFarm = animal is FarmAnimal;
            bool isTurned = (isOfFarm ? animal.FacingDirection == 3 : animal.flip) || animal.Sprite.CurrentAnimation is { Count: > 0 } moves && moves[Math.Clamp(animal.Sprite.currentAnimationIndex, 0, moves.Count - 1)].flip;
            int side = animal.FacingDirection switch { 1 => 1, 3 => -1, _ => 0 };
            Point head = Heads.Of(sheet, piece, isTurned ? -side : side);
            // the corner of the picture, as the game places it
            Vector2 corner = isOfFarm
                ? animal.Position + new Vector2(0f, 2f * animal.yJumpOffset - 24f)
                : new Vector2(body.Center.X - piece.Width * 2f, animal.Position.Y + body.Height / 2f - piece.Height * 3f + animal.yJumpOffset);
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, corner + new Vector2(isTurned ? piece.Width - head.X : head.X, head.Y) * 4f);
            b.Draw(art, at, new Rectangle(296 + i % 4 * 10, 240, 9, 7), Color.White, 0f, new Vector2(4.5f, 5f), 4f, SpriteEffects.None, Math.Max(0.0002f, (body.Center.Y + 4.6f + animal.Position.X / 20000f) / 10000f));
        }
    }

    // ------------------------------------------------------------------ 28 December, or 1 April
    private static IEnumerator Prank(Here here)
    {
        HatBody one = here.Body!;
        one.Look.Wear("up", "side");
        Speak(here, F("fools.before"));
        yield return 3600.0;
        while (!Moment.IsFree)
            yield return null;
        Game1.playSound("purchaseClick");
        Game1.addHUDMessage(new HUDMessage(F("fools.hud", new { cloudName = here.Home.ShownName }), HUDMessage.newQuest_type) { timeLeft = 8000f });
        one.Look.Wear("left", "side");
        yield return 5200.0;
        one.Look.Wear("happy", "laugh", "raised");
        Scatter(one.currentLocation, () => LittleThings.Confetti(one.currentLocation, one.Ground - new Vector2(0f, one.Height + 110f), 24));
        yield return Hop(here, 3, 30f);
        yield return Boxed(here, (F("fools.1"), Glad), (F("fools.2"), Winks));
        one.Look.Arms = null;
    }

    // ------------------------------------------------------------------ the two days that are hard for some
    private static IEnumerator ParentsDay(Here here, Feast feast)
    {
        string which = feast == Feast.Mother ? "mother" : "father";
        yield return Boxed(here, (F(which + ".1"), Plain), (F(which + ".2"), Fond), (F("parents.hide"), Calm));
        Farmer me = Game1.player;
        string? child = FeastRoom.SmallOnes(me).FirstOrDefault()?.displayName ?? GrownChildren.Stage.FamilyLife.Mine(me).Select(static one => one.DisplayName).FirstOrDefault();
        if (child != null)
            yield return Present(here, ItemRegistry.Create("(O)211"), F("gift.parents", new { childName = child }), GiftDone);
    }

    // ------------------------------------------------------------------ a day that the player wrote on the calendar
    private static IEnumerator OwnDay(Here here, MarkedDay mark)
    {
        yield return Approach(here);
        Remember(here, KeyOf(mark, RealDays.Now));
        string kind = mark.Kind is "star" or "candle" ? mark.Kind : "heart";
        yield return Boxed(here, (F("own." + kind, new { name = mark.Name }), kind == "candle" ? Calm : Glad), (F($"own.{kind}.2", MyName), Fond));
        if (kind == "candle")
            yield return PutCandle(here);
    }

    // ------------------------------------------------------------------ 30 July
    /// <summary>She goes to town and comes back with the best friend of the player on her head.</summary>
    private static IEnumerator FriendsDay(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        Farmer me = Game1.player;
        NPC? friend = me.friendshipData.Pairs.Where(static pair => pair.Value.Points >= 250 && !pair.Value.IsMarried() && !pair.Value.IsDating()).OrderByDescending(static pair => pair.Value.Points)
            .Select(static pair => Game1.getCharacterFromName(pair.Key)).FirstOrDefault(static who => who is { IsVillager: true, IsInvisible: false, Sprite: { SpriteWidth: 16, SpriteHeight: 32, Texture.IsDisposed: false } });
        if (friend == null)
        {
            yield return Boxed(here, (F("friends.alone.1"), Glad), (F("friends.alone.2", MyName), Fond));
            yield return Present(here, ItemRegistry.Create("(O)223", 3), F("gift.friends.alone"), GiftDone);
            yield break;
        }
        object tokens = new { friend = friend.displayName, playerName = me.Name };
        yield return Boxed(here, (F("friends.1"), Glad), (F("friends.2"), Winks));
        yield return OffScreen(here);
        one.IsHidden = true;
        yield return 2600.0;
        one.Look.HasHat = false;
        one.Rider = friend;
        one.Look.Wear("tight", "wavy");
        one.Ground = Inside(place, Feet(me) + new Vector2(-(Game1.viewport.Width / 2f + 170f), 40f));
        one.Height = 230f;
        one.IsHidden = false;
        yield return Fly(here, SpotNear(place, Feet(me), 3f, 4.4f), 30f, 4.6f, keepsFace: true);
        yield return Land(here);
        int side = one.Ground.X < Feet(me).X ? 1 : -1;
        one.Rider = null;
        var body = new Caller(friend, place, one.Ground + new Vector2(side * 84f - 32f, -44f)) { FacingDirection = side > 0 ? 1 : 3 };
        here.Real.Friend = body;
        body.Cheer(500);
        Sound("dwoop", one, 0.7f);
        one.Look.HasHat = true;
        one.Look.Wear("happy", "smile");
        double Says(string key)
        {
            string words = F(key, tokens);
            int lasts = HatWords.TimeFor(words);
            HatBody.Whisper(body, words, lasts);
            return lasts + 350;
        }
        yield return 500.0;
        yield return Says("friends.hello");
        yield return Says("friends.kind");
        Scatter(place, () => LittleThings.Hearts(place, body.Position + new Vector2(32f, -90f), 6));
        yield return Says("friends.cookies");
        yield return Present(here, ItemRegistry.Create("(O)223", 3), F("gift.friends"), GiftDone);
        yield return Says("friends.leave");
        yield return Fly(here, body.Position + new Vector2(32f, 46f), 0f, 5f);
        here.Real.Friend = null;
        one.Look.HasHat = false;
        one.Rider = friend;
        one.Look.Wear("tight", "smile");
        Sound("dwoop", one, 0.7f);
        yield return 500.0;
        yield return OffScreen(here);
        one.Rider = null;
        one.IsHidden = true;
        one.Look.HasHat = true;
        yield return 9000.0;
        one.IsHidden = false;
    }

    // ------------------------------------------------------------------ drawing all of it
    private static void DrawDays(SpriteBatch b, Here here)
    {
        GameLocation place = Game1.currentLocation;
        RealDay day = here.Real;
        if (place is Farm)
        {
            DrawCandle(b, here);
            DrawEggs(b, here);
        }
        if (day.HasBows)
            DrawBows(b, here, place);
        if (day.Friend is { } friend && ReferenceEquals(friend.currentLocation, place))
            friend.Draw(b);
    }

    private static void DrawDaysAbove(SpriteBatch b, Here here)
    {
        DrawFires(b, here);
        if (Game1.currentLocation is Farm)
            DrawCandleLight(b, here);
        if (here.Real.Friend is { } friend && ReferenceEquals(friend.currentLocation, Game1.currentLocation))
            friend.drawAboveAlwaysFrontLayer(b);
    }
}
