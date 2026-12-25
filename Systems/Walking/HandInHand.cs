using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// A couple walks hand in hand: two small hands, each in the skin of its owner, that find each other when the couple is side
/// by side. Every player sees the hands of everybody, because only where people stand is needed to know it.
/// </summary>
internal static class HandInHand
{
    /// <summary>Pixels between the middle of one and the middle of the other: what two arms leave.</summary>
    internal const float Gap = 46f;

    private const float Height = 22f;               // over the ground

    /// <summary>The skin of somebody: the light, the shade and the line around it.</summary>
    private readonly record struct Skin(Color Light, Color Shade, Color Line);

    private sealed class Pair
    {
        public float Grip;
        public double Seen, NextHeart, Since;
    }

    private static readonly Dictionary<(long, string), Pair> Pairs = new();
    private static readonly Dictionary<string, Skin> Skins = new(StringComparer.Ordinal);
    private static readonly Dictionary<(Skin, Skin), Texture2D> Hands = new();

    /// <summary>Whether these two would take each other's hand if they stood side by side.</summary>
    internal static bool Would(NPC who, Farmer owner)
    {
        if (!TogetherOptions.Current.HoldHands || who.Age == NPC.child || who.Sprite is not { SpriteWidth: 16, SpriteHeight: 32 } || who.IsInvisible || who.isSleeping.Value)
            return false;
        if (owner.isRidingHorse() || owner.swimming.Value || owner.bathingClothes.Value || owner.UsingTool || owner.IsSitting() || owner.IsCarrying() || owner.hidden.Value)
            return false;
        return owner.friendshipData.TryGetValue(who.Name, out Friendship? bond) && !bond.RoommateMarriage && (bond.IsDating() || bond.IsEngaged() || bond.IsMarried());
    }

    /// <summary>For how long this couple has been holding hands, in milliseconds.</summary>
    internal static double HeldFor(Farmer owner, string who) =>
        Pairs.TryGetValue((owner.UniqueMultiplayerID, who), out Pair? pair) && pair.Grip > 0.9f ? pair.Seen - pair.Since : 0;

    private static bool Reach(Vector2 a, Vector2 b) => MathF.Abs(a.Y - b.Y) < 11f && MathF.Abs(a.X - b.X) is > 32f and < 60f;

    // ------------------------------------------------------------------ drawing
    /// <summary>Drawn among the people of the map, in front of the two of them.</summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        if (!TogetherOptions.Current.HoldHands || Game1.eventUp)
            return;
        double now = Game1.currentGameTime.TotalGameTime.TotalMilliseconds;
        foreach (Farmer farmer in place.farmers)
        {
            Vector2 mine = Trail.FeetOf(farmer);
            foreach (NPC who in place.characters)
            {
                Vector2 theirs = Trail.FeetOf(who);
                if (MathF.Abs(theirs.X - mine.X) > 90f || MathF.Abs(theirs.Y - mine.Y) > 40f)
                    continue;
                bool near = Reach(mine, theirs) && Would(who, farmer) && Follows(who, farmer);
                var key = (farmer.UniqueMultiplayerID, who.Name);
                if (!Pairs.TryGetValue(key, out Pair? pair))
                {
                    if (!near)
                        continue;
                    Pairs[key] = pair = new Pair { Seen = now, NextHeart = now + 1200 };
                }
                float past = (float)Math.Clamp(now - pair.Seen, 0, 60);
                if (now - pair.Seen > 500)
                    pair.Grip = 0f;
                pair.Seen = now;
                if (pair.Grip <= 0f)
                    pair.Since = now;
                pair.Grip = Math.Clamp(pair.Grip + (near ? past / 220f : -past / 90f), 0f, 1f);
                if (pair.Grip > 0.4f)
                    Hold(b, farmer, who, mine, theirs, pair, near, now);
            }
        }
    }

    private static bool Follows(NPC who, Farmer owner) => NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out var info) && info.IsFollowing && (info.FarmerId == owner.UniqueMultiplayerID || info.FarmerId == 0);

    private static void Hold(SpriteBatch b, Farmer farmer, NPC who, Vector2 mine, Vector2 theirs, Pair pair, bool near, double now)
    {
        Texture2D hands = mine.X < theirs.X ? Joined(SkinOf(farmer), SkinOf(who)) : Joined(SkinOf(who), SkinOf(farmer));
        float swing = farmer.isMoving() || who.isMoving() ? MathF.Round(MathF.Sin((float)now * 0.0118f)) * 4f : 0f;
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, (mine + theirs) / 2f - new Vector2(0f, Height + Math.Max(0f, swing)));
        float depth = Math.Max(farmer.StandingPixel.Y, who.StandingPixel.Y) / 10000f + 0.0006f;
        b.Draw(hands, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), null, Color.White, 0f, new Vector2(hands.Width / 2f, hands.Height / 2f), 4f, SpriteEffects.None, depth);

        if (now < pair.NextHeart || !near || Game1.activeClickableMenu != null)
            return;
        pair.NextHeart = now + Game1.random.Next(6500, 13000);
        Vector2 from = (mine + theirs) / 2f - new Vector2(10f, Height + 74f);
        farmer.currentLocation.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(211, 428, 7, 6), 1700f, 1, 0, from, false, false, 1f, 0.012f, Color.White, 3f, 0.004f, 0f, 0f)
        {
            motion = new Vector2(0f, -0.55f),
            xPeriodic = true,
            xPeriodicLoopTime = 1500f,
            xPeriodicRange = 7f
        });
    }

    /// <summary>Two hands that hold each other, four painted pixels wide: the arms of the drawings of the game do the rest.</summary>
    private static Texture2D Joined(Skin left, Skin right)
    {
        if (Hands.TryGetValue((left, right), out Texture2D? hands) && !hands.IsDisposed)
            return hands;
        Color none = Color.Transparent;
        hands = new Texture2D(Game1.graphics.GraphicsDevice, 4, 4);
        hands.SetData(new[]
        {
            none, left.Line, right.Line, none,
            left.Light, left.Light, right.Light, right.Light,
            left.Shade, left.Light, right.Shade, right.Shade,
            none, left.Line, right.Line, none
        });
        Hands[(left, right)] = hands;
        return hands;
    }

    // ------------------------------------------------------------------ the skin of each one
    private static Skin SkinOf(Farmer farmer)
    {
        string key = "#" + farmer.skin.Value;
        if (Skins.TryGetValue(key, out Skin skin))
            return skin;
        skin = Shaded(new Color(249, 174, 137));
        var tones = Game1.content.Load<Texture2D>("Characters\\Farmer\\skinColors");
        int row = Math.Clamp(farmer.skin.Value, 0, tones.Height - 1);
        var three = new Color[tones.Width];
        tones.GetData(0, new Rectangle(0, row, tones.Width, 1), three, 0, three.Length);
        if (three.Length >= 3)
            skin = new Skin(three[2], three[1], three[0]);
        return Skins[key] = skin;
    }

    /// <summary>The tone that the face and the hands have in common, in the first drawing of their sheet.</summary>
    private static Skin SkinOf(NPC who)
    {
        if (Skins.TryGetValue(who.Name, out Skin skin))
            return skin;
        var light = new Color(249, 174, 137);
        Texture2D? sheet = who.Sprite?.Texture;
        if (sheet is { IsDisposed: false, Width: >= 16, Height: >= 32 })
        {
            var body = new Color[16 * 32];
            sheet.GetData(0, new Rectangle(0, 0, 16, 32), body, 0, body.Length);
            var face = new Dictionary<Color, int>();
            for (int y = 9; y < 18; y++)
            {
                for (int x = 4; x < 12; x++)
                    Count(face, body[y * 16 + x]);
            }
            // the hands are at the ends of the arms: the first and the last points of each row
            var hands = new Dictionary<Color, int>();
            for (int y = 19; y < 26; y++)
            {
                int first = 0, last = 15;
                while (first < 16 && body[y * 16 + first].A < 250)
                    first++;
                while (last >= 0 && body[y * 16 + last].A < 250)
                    last--;
                for (int i = 0; i < 4 && first < 16; i++)
                {
                    Count(hands, body[y * 16 + Math.Min(15, first + i)]);
                    Count(hands, body[y * 16 + Math.Max(0, last - i)]);
                }
            }

            float best = 0f;
            foreach ((Color tone, int inFace) in face)
            {
                int bright = tone.R + tone.G + tone.B, vivid = tone.R - tone.B, inHands = hands.GetValueOrDefault(tone);
                if (bright is < 200 or > 738 || tone.G > tone.R || tone.B > tone.G + 12 || vivid > tone.R * 0.93f || tone.R - tone.G > 130)
                    continue;
                float worth = Math.Min(inFace, 14) + bright / 60f + (inHands > 1 ? Math.Min(inHands, 8) * 3 + 20 : 0);
                if (vivid > tone.R * 0.8f || tone.R - tone.G > 95)
                    worth -= 14f;           // more likely hair
                if (vivid < 20 && inHands < 4)
                    worth -= 12f;           // more likely an eye or a beard
                if (worth <= best)
                    continue;
                best = worth;
                light = tone;
            }
        }
        return Skins[who.Name] = Shaded(light);

        static void Count(Dictionary<Color, int> times, Color tone)
        {
            if (tone.A >= 250)
                times[tone] = times.GetValueOrDefault(tone) + 1;
        }
    }

    private static Skin Shaded(Color light) => new(light, Color.Lerp(light, new Color(150, 40, 60), 0.34f), Color.Lerp(light, new Color(70, 0, 40), 0.82f));

    internal static void Forget()
    {
        Pairs.Clear();
        Skins.Clear();
        foreach (Texture2D hands in Hands.Values)
            hands.Dispose();
        Hands.Clear();
    }
}
