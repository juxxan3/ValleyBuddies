using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Card;

/// <summary>
/// The companions in the corner of the screen, each of them leaning out of a cloud under the sky they have over their heads.
/// Their face changes with what happens to the two of you, and everything around them can be touched: themselves to open the
/// wheel, what they are wishing for, the backpack they carry and the five stars of the strike.
/// </summary>
internal static class LivingCard
{
    private enum Part { None, Person, Wish, Stars, Bag }

    private const int Edge = 8, BigWide = 164, BigTall = 126, SmallWide = 116, SmallTall = 82, Pixel = 2;
    private const double BirthMs = 620, LeaveMs = 380, TellMs = 3800, QuietMs = 9000, FightMs = 4000;

    /// <summary>One companion of the corner.</summary>
    private sealed class Friend
    {
        public NPC Who = null!;
        public Vector2 At;
        public bool Big, Placed, Couple, Fighting, Breathless, WishDone, WasMet;
        public double Born, Gone = -1, Tells = -1, Quiet, Glad = -1, Hurt = -9999, Star = -9999, Granted = -9999, Fought = -9999;
        public string State = string.Empty, Picture = string.Empty;
        public SkyMoment? Wish;
        public int Face, Lit, Items;
        public float Hop, Open, Unfolded, Strength = -1f, Swell, Pointing;
        public double PointedAt = -9999;
        public Vector2 PointsFrom;
        public Texture2D? HeadSheet;
        public Rectangle Head;
        public SkyKind Sky;
        public CloudMood Clouds;
        public Rectangle Body, WishBox, StarBox, BagBox, StrikeBox;
        public Part Over, Told = Part.Person;

        public string NameText = string.Empty;
        public int Stamp;
        public SpriteFont? NameFont, WordsFont;
        public CloudText? Name, Words;
    }

    private sealed class Corner
    {
        public readonly List<Friend> Friends = new();
        public double Last = -9999;
        public float X = -1f, Y = -1f;
        public Point Touched;                                       // only on a phone: the last place that was touched, and when
        public double TouchedAt = -9999;
        public Rectangle Area;
    }

    private static readonly PerScreen<Corner> Corners = new(() => new Corner());

    internal static bool Enabled => TogetherOptions.Current.LivingCard;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Forget() => Corners.ResetAllScreens();

    /// <summary>Whether a point of the interface is on the card.</summary>
    internal static bool Has(int x, int y) => Enabled && Corners.Value.Area.Contains(x, y);

    // ------------------------------------------------------------------ the corner
    /// <summary>Draws everybody and returns the part of the screen they take, without the words that unfold for a moment.</summary>
    internal static Rectangle Draw(SpriteBatch b, List<CompanionHudSnapshot> people, bool underground, bool bottom)
    {
        Corner corner = Corners.Value;
        double now = Now;
        float past = (float)Math.Clamp(now - corner.Last, 0, 100);
        bool away = now - corner.Last > 600;                        // a menu or a scene was in front: nothing has to be told again
        corner.Last = now;
        Meet(corner, people, now);
        if (corner.Friends.Count == 0)
        {
            corner.X = corner.Y = -1f;
            corner.Area = Rectangle.Empty;
            return Rectangle.Empty;
        }

        bool big = people.Count == 1 || people.Count == 0 && corner.Friends[0].Big;
        // on a phone everything here is drawn at the same size of the glass at any zoom; on a computer the size is always 1
        float size = PhoneScreen.CornerSize;
        int height = PhoneScreen.View(size).Y, wide = big ? BigWide : SmallWide, tall = big ? BigTall : SmallTall, x = Edge, top = underground ? 88 : Edge;
        int y = bottom ? 0 : PhoneScreen.IsPhone ? top : HudCorner.FirstFreeRow(HudCorner.CompanionCard, HudCorner.BelowToolbar(HudCorner.BelowGameSigns(top), Edge, wide), Edge, wide);
        int rows = big ? 1 : Math.Clamp((height - (bottom ? 40 : y) - 110) / SmallTall, 1, Math.Max(1, people.Count)), columns = (Math.Max(1, people.Count) + rows - 1) / rows;
        if (bottom)
            y = Math.Max(16, height - rows * tall - 12);
        if (PhoneScreen.IsPhone)
            (x, y) = PhoneScreen.Corner(wide * columns, tall * rows, Edge, top, bottom, size);
        corner.X = corner.X < 0f || away ? x : MathHelper.Lerp(x, corner.X, MathF.Exp(-past * 0.011f));
        corner.Y = corner.Y < 0f || away ? y : MathHelper.Lerp(y, corner.Y, MathF.Exp(-past * 0.011f));

        Point mouse = new(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        if (PhoneScreen.IsPhone)
            mouse = UnderFinger(corner, mouse, now, size);
        for (int i = 0; i < people.Count; i++)
        {
            Friend friend = Find(corner, people[i].PrimaryNpc)!;
            var home = new Vector2(corner.X + i / rows * wide + (big ? 62 : 45), corner.Y + i % rows * tall + (big ? 60 : 42));
            friend.At = !friend.Placed || away || friend.Big != big ? home : Vector2.Lerp(home, friend.At, MathF.Exp(-past * 0.011f));
            friend.Big = big;
            friend.Placed = true;
            Look(friend, people[i], mouse, past, now, away);
        }
        PhoneScreen.Open(b, size);
        foreach (Friend friend in corner.Friends)
            Paint(b, friend, now);
        foreach (Friend friend in corner.Friends)
            Tell(b, friend, now, past, size);
        PhoneScreen.Close(b, size);

        return corner.Area = PhoneScreen.Out(new Rectangle((int)corner.X, (int)corner.Y, wide * columns, tall * rows), size);
    }

    /// <summary>The place that is being touched on a phone, in our pixels. Out of the screen when it was touched a while ago.</summary>
    private static Point UnderFinger(Corner corner, Point touch, double now, float size)
    {
        if (touch != corner.Touched)
            (corner.Touched, corner.TouchedAt) = (touch, now);
        return now - corner.TouchedAt > PhoneScreen.RestMs ? new Point(-9999, -9999) : new Point(PhoneScreen.In(touch.X, size), PhoneScreen.In(touch.Y, size));
    }

    private static Friend? Find(Corner corner, NPC who)
    {
        foreach (Friend friend in corner.Friends)
        {
            if (friend.Who.Name == who.Name)
                return friend;
        }
        return null;
    }

    /// <summary>Who has come and who has gone since the last look.</summary>
    private static void Meet(Corner corner, List<CompanionHudSnapshot> people, double now)
    {
        for (int i = corner.Friends.Count - 1; i >= 0; i--)
        {
            Friend friend = corner.Friends[i];
            bool here = false;
            foreach (CompanionHudSnapshot person in people)
                here |= person.PrimaryNpc.Name == friend.Who.Name;
            if (here)
                continue;
            if (friend.Gone < 0)
            {
                friend.Gone = now;
                friend.Face = CloudIcons.Sad;
            }
            if (now - friend.Gone > LeaveMs)
                corner.Friends.RemoveAt(i);
        }
        foreach (CompanionHudSnapshot person in people)
        {
            Friend? known = Find(corner, person.PrimaryNpc);
            if (known == null)
                corner.Friends.Add(known = new Friend { Born = now, Couple = CloudWheel.IsRomantic(person.PrimaryNpc) });
            else if (known.Gone >= 0)
                (known.Gone, known.Born) = (-1, now);
            known.Who = person.PrimaryNpc;
        }
    }

    // ------------------------------------------------------------------ what they are living
    private static void Look(Friend friend, in CompanionHudSnapshot person, Point mouse, float past, double now, bool away)
    {
        NPC who = friend.Who;
        friend.Sky = SkyDisc.Over(who.currentLocation);
        friend.Clouds = SkyDisc.CloudsOf(friend.Sky);
        friend.Over = PartAt(friend, mouse.X, mouse.Y);

        // the caves: how much strength they have left, and whether they are fighting
        bool cave = NpcActionExecutor.IsUndergroundDangerLocation(who.currentLocation);
        float strength = -1f;
        friend.Breathless = false;
        if (cave && NpcActionExecutor.Instance.TryGetCompanionState(who.Name, out CompanionState? state))
        {
            if (state.MaxMorale > 0)
            {
                friend.Breathless = state.IsRecoveringBreath;
                strength = friend.Breathless ? 0f : Math.Clamp((float)state.CurrentMorale / state.MaxMorale, 0f, 1f);
            }
            if (state.LastCaveAttackTick > 0 && ModEntry.CurrentTick < state.LastCaveAttackTick + 60)
                friend.Fought = now;
        }
        if (strength >= 0f && friend.Strength > strength + 0.01f)
        {
            friend.Hurt = now;
            friend.Hop = -2f;
        }
        friend.Strength = strength;
        friend.Fighting = cave && now - friend.Fought < FightMs;

        // the wish and the stars
        friend.Wish = SkyMoments.WishOf(who.Name);
        bool done = friend.Wish != null && SkyMoments.IsWishDone(who.Name);
        if (done && !friend.WishDone && friend.WasMet && !away)
        {
            friend.Granted = now;
            friend.Glad = now + 9000;
        }
        friend.WishDone = done;
        int lit = DuoModule.Enabled ? (int)(DuoModule.FilledOf(who.Name) * DuoModule.Stars + 0.001f) : 0;
        if (lit > friend.Lit)
            friend.Star = now;
        friend.Lit = lit;
        friend.Items = ModEntry.Config?.EnableCompanionBackpack != false ? CompanionBackpackService.Instance.GetStoredItemCount(who.Name) : 0;

        // what they do, in one word: when it changes they tell it
        (string key, string picture) = StateOf(friend, person);
        if (key != friend.State)
        {
            if (friend.WasMet && !away && now > friend.Quiet)
            {
                friend.Tells = now + TellMs;
                friend.Quiet = now + QuietMs;
            }
            (friend.State, friend.Picture) = (key, picture);
        }
        if (!friend.WasMet)
        {
            friend.WasMet = true;
            friend.Tells = now + BirthMs + TellMs;
            friend.Quiet = now + QuietMs;
        }

        int face = FaceOf(friend, now);
        if (face != friend.Face)
        {
            friend.Face = face;
            friend.Hop = 2.6f;
        }
        friend.Hop *= MathF.Exp(-past * 0.012f);
        friend.Swell = MathHelper.Lerp(friend.Over == Part.Person ? 1f : 0f, friend.Swell, MathF.Exp(-past * 0.018f));
    }

    /// <summary>The words (a key of the texts) and the picture of what a companion is doing.</summary>
    private static (string Key, string Picture) StateOf(Friend friend, in CompanionHudSnapshot person)
    {
        if (friend.Breathless)
            return ("card.breath", "(O)349");
        if (friend.Fighting)
            return ("card.fight", "(W)4");
        if (HandInHand.HeldFor(Game1.player, friend.Who.Name) > 700)
            return ("card.hand", "own:heart");
        if (person.Icon == CompanionHudActivityIcon.Following)
            return ("card.with", "own:steps");
        return (person.StatusI18nKey, person.Icon switch
        {
            CompanionHudActivityIcon.Waiting => "(F)0",
            CompanionHudActivityIcon.Watering => "(T)WateringCan",
            CompanionHudActivityIcon.Mining => "(T)Pickaxe",
            CompanionHudActivityIcon.Fishing => "(T)BambooPole",
            CompanionHudActivityIcon.Animals => "own:chicken",
            CompanionHudActivityIcon.Harvesting => "(O)276",
            CompanionHudActivityIcon.Tidying => "own:crate",
            _ => "(T)Axe"
        });
    }

    private static int FaceOf(Friend friend, double now)
    {
        int glad = friend.Couple ? CloudIcons.Love : CloudIcons.Happy;
        if (friend.Breathless || now - friend.Hurt < 1200)
            return CloudIcons.Sad;
        if (now < friend.Glad)
            return glad;
        if (friend.Fighting || friend.Lit >= DuoModule.Stars)
            return DuoArts.CanStrike(friend.Who) ? DuoArts.Of(friend.Who).Face : CloudIcons.Neutral;
        if (friend.Over != Part.None)
            return glad;
        if (friend.Who.IsEmoting && friend.Who.CurrentEmote is 20 or 32 or 28 or 60)
            return friend.Who.CurrentEmote switch { 28 => CloudIcons.Sad, 32 => CloudIcons.Happy, _ => glad };
        if (CloudSpeech.MoodOf(friend.Who) is { } mood)
        {
            return mood switch
            {
                CloudMood.Love => glad,
                CloudMood.Sad => CloudIcons.Sad,
                CloudMood.Sunny or CloudMood.Shiny or CloudMood.Music or CloudMood.Yummy or CloudMood.Breeze => CloudIcons.Happy,
                _ => CloudIcons.Neutral
            };
        }
        return friend.State == "card.hand" ? CloudIcons.Happy : CloudIcons.Neutral;
    }

    // ------------------------------------------------------------------ drawing
    private static void Paint(SpriteBatch b, Friend friend, double now)
    {
        NPC who = friend.Who;
        float open = friend.Gone >= 0 ? 1f - (float)Math.Clamp((now - friend.Gone) / LeaveMs, 0, 1) : (float)Math.Clamp((now - friend.Born) / BirthMs, 0, 1);
        friend.Open = open;
        if (open <= 0f)
            return;

        // the head: it nods while they talk and goes up and down while they walk
        float hop = friend.Hop;
        if (CloudSpeech.IsTalking(who))
            hop = Math.Max(hop, MathF.Abs(MathF.Sin((float)now * 0.0125f)) * 1.9f);
        else if (who.isMoving())
            hop = Math.Max(hop, MathF.Abs(MathF.Sin((float)now * 0.0085f)) * 1.3f);
        Vector2 at = friend.At;
        double hurt = now - friend.Hurt;
        if (hurt < 420)
            at.X += MathF.Sin((float)hurt * 0.055f) * 4f * (1f - (float)hurt / 420f);

        float light = who.currentLocation != Game1.currentLocation ? 0.88f : 1f;
        if (friend.Big)
            CloudMedallion.Draw(b, who, friend.Face, friend.Sky, friend.Clouds, at, 1f + 0.04f * friend.Swell, open, light, now, hop, friend.Strength);
        else
            CloudMedallion.DrawSmall(b, who, friend.Face, friend.Sky, friend.Clouds, at, open, light, now, hop, friend.Strength);

        float reach = friend.Big ? CloudMedallion.Reach : CloudMedallion.SmallReach;
        friend.Body = new Rectangle((int)(at.X - reach), (int)(at.Y - reach), (int)(reach * 2f), (int)(reach * 2f) + (friend.Big ? 12 : 0));
        friend.WishBox = friend.StarBox = friend.BagBox = friend.StrikeBox = Rectangle.Empty;
        float grown = Math.Clamp((open - 0.62f) / 0.38f, 0f, 1f);
        if (grown <= 0f)
            return;

        if (friend.Big)
            PaintName(b, friend, at + new Vector2(0f, 41f), grown, now);
        PaintStars(b, friend, at, reach, grown, now);
        PaintWish(b, friend, at + (friend.Big ? new Vector2(62f, -31f) : new Vector2(44f, -21f)), reach, grown, now);
        PaintBag(b, friend, at + (friend.Big ? new Vector2(-48f, 9f) : new Vector2(-30f, 18f)), grown);
        PaintState(b, friend, at + (friend.Big ? new Vector2(54f, 12f) : new Vector2(36f, 18f)), grown, now);
    }

    /// <summary>The name, on the bank of cloud they lean on, or on one of its own when it is long.</summary>
    private static void PaintName(SpriteBatch b, Friend friend, Vector2 at, float grown, double now)
    {
        string text = friend.Who.displayName ?? friend.Who.Name;
        if (friend.Name == null || !ReferenceEquals(friend.NameFont, Game1.smallFont) || text != friend.NameText)
        {
            friend.Name = CloudText.Fit(Game1.smallFont, text, 2000);
            friend.NameText = text;
            friend.NameFont = Game1.smallFont;
        }
        CloudInk ink = CloudMoods.Ink(friend.Clouds);
        if (friend.Name.Width > 74f)
        {
            CloudSheet plate = CloudSpeech.SheetFor(new Point(((int)friend.Name.Width + 14) / 4 * 4, Math.Max(18, (int)friend.Name.Height + 3) / 2 * 2), friend.Clouds, 1);
            at.X = Math.Max(at.X, plate.BodyWidth / 2f + 8f);       // a very long name does not leave the screen
            DrawCloud(b, plate, at, grown, now, 1f, 0.12f);
        }
        if (grown > 0.6f)
            friend.Name.Draw(b, at, ink.Text * ((grown - 0.6f) / 0.4f));
    }

    /// <summary>The five stars around the window. They are only there where there is something to fight, or while they keep light.</summary>
    private static void PaintStars(SpriteBatch b, Friend friend, Vector2 at, float reach, float grown, double now)
    {
        if (!DuoModule.Enabled || friend.Strength < 0f && friend.Lit == 0 || !DuoArts.CanStrike(friend.Who))
            return;
        bool ready = friend.Lit >= DuoModule.Stars;
        float ring = reach + (friend.Big ? 1f : 0f), pixel = friend.Big ? 2f : 1.5f;
        double since = now - friend.Star;
        for (int i = 0; i < DuoModule.Stars; i++)
        {
            // from the left cheek to the right one, over the hair; once they are all lit they dance around the window
            float way = MathF.PI * (1.17f + 0.165f * i);
            if (ready)
                way += (float)(DuoModule.ReadyFor(friend.Who.Name) * 0.0012);
            Vector2 star = at + new Vector2(MathF.Cos(way), MathF.Sin(way)) * (ring * grown);
            star = new Vector2(MathF.Round(star.X), MathF.Round(star.Y));
            bool on = i < friend.Lit;
            if (!ready)
            {
                b.Draw(Game1.staminaRect, new Rectangle((int)star.X - 4, (int)star.Y - 4, 8, 8), new Color(24, 20, 48) * (0.85f * grown));
                b.Draw(Game1.staminaRect, new Rectangle((int)star.X - 2, (int)star.Y - 2, 4, 4), new Color(132, 134, 184) * grown);
            }
            if (!on)
                continue;
            float jump = i == friend.Lit - 1 && since < 520 ? 1f + 1.3f * MathF.Sin((float)since / 520f * MathF.PI) : 1f;
            SkyInk.Shine(b, star, SkyInk.Medium, false, 0.5f * grown, pixel * jump * 1.5f);
            SkyInk.Star(b, star, SkyInk.Medium, false, grown, pixel * jump, now, i);
        }
        friend.StarBox = new Rectangle((int)(at.X - ring - 8), (int)(at.Y - ring - 10), (int)(ring * 2f) + 16, (int)(ring * 0.55f));
    }

    /// <summary>The wish of today in a thought of their own; when it has come true, the star it became.</summary>
    private static void PaintWish(SpriteBatch b, Friend friend, Vector2 at, float reach, float grown, double now)
    {
        if (friend.Wish is not { } wish)
            return;
        float sway = MathF.Sin((float)now * 0.0019f + friend.NameText.Length) * 1.6f;
        bool over = friend.Over == Part.Wish;
        friend.WishBox = new Rectangle((int)at.X - 24, (int)at.Y - 22, 48, 44);
        if (friend.WishDone)
        {
            double since = now - friend.Granted;
            float jump = since < 700 ? 1f + 1.4f * MathF.Sin((float)since / 700f * MathF.PI) : over ? 1.25f : 1f;
            // a piece of night, so it can be seen over the sand at noon
            Vector2 star = at + new Vector2(-3f, sway);
            DrawCloud(b, CloudSpeech.SheetFor(new Point(12, 10), CloudMood.Night, 0), star, grown, now, Pixel, 0.16f);
            SkyInk.Star(b, star, SkyInk.Large, false, grown, 2f * jump, now, 3);
            return;
        }

        at.Y += sway;
        CloudSheet cloud = CloudSpeech.SheetFor(new Point(17, 13), friend.Clouds, 0);
        // two loose puffs come out of the hair
        for (int i = 1; i < CloudSheet.TailPuffs; i++)
        {
            Rectangle puff = cloud.Tail(i);
            Vector2 from = Vector2.Lerp(friend.At + Vector2.Normalize(at - friend.At) * (reach - 4f), at, i == 1 ? 0.36f : 0.05f) + new Vector2(0f, 8f - i * 2f);
            b.Draw(cloud.Texture, new Vector2(MathF.Round(from.X), MathF.Round(from.Y)), puff, Color.White * grown, 0f, new Vector2(puff.Width / 2f, puff.Height / 2f), Pixel, SpriteEffects.None, 1f);
        }
        DrawCloud(b, cloud, at, grown, now, Pixel, 0.16f);
        if (grown > 0.5f)
            CloudIcons.Draw(b, wish.Picture, at, 32, Color.White * ((grown - 0.5f) * 2f), over ? 1.2f : 1f, over ? MathF.Sin((float)now * 0.011f) * 0.12f : 0f);
    }

    private static void PaintBag(SpriteBatch b, Friend friend, Vector2 at, float grown)
    {
        if (friend.Items <= 0)
            return;
        bool over = friend.Over == Part.Bag;
        CloudIcons.Draw(b, "cursors:257,1436,9,13", at, 24, Color.White * grown, over ? 1.2f : 1f);
        Utility.drawTinyDigits(friend.Items, b, at + new Vector2(4f, 2f), 2f, 1f, Color.White * grown);
        friend.BagBox = new Rectangle((int)at.X - 14, (int)at.Y - 16, 30, 32);
    }

    /// <summary>What they are doing, in a puff at their side; with the five stars lit, the key that calls them.</summary>
    private static void PaintState(SpriteBatch b, Friend friend, Vector2 at, float grown, double now)
    {
        if (friend.Lit >= DuoModule.Stars)
        {
            float beat = MathF.Abs(MathF.Sin((float)now * 0.0052f)) * 4f;
            if (PhoneScreen.IsPhone)
            {
                // a phone has no keys: the sword is there to be touched
                Vector2 middle = at + new Vector2(4f, 4f - beat);
                DrawCloud(b, CloudSpeech.SheetFor(new Point(17, 13), friend.Clouds, 0), middle, grown, now, Pixel, 0.16f);
                CloudIcons.Draw(b, "(W)4", middle, 32, Color.White * grown, 1f);
                friend.StrikeBox = new Rectangle((int)at.X - 20, (int)at.Y - 18, 48, 44);
                return;
            }
            DuoModule.DrawKey(b, at + new Vector2(4f, 4f - beat), 0.9f, grown);
            return;
        }
        CloudSheet puff = CloudSpeech.SheetFor(new Point(12, 10), friend.Clouds, 2);
        DrawCloud(b, puff, at, grown, now, Pixel, 0.16f);
        if (grown > 0.5f)
            CloudIcons.Draw(b, friend.Picture, at + new Vector2(0f, -1f), 32, Color.White * ((grown - 0.5f) * 2f), 0.82f);
    }

    private static void DrawCloud(SpriteBatch b, CloudSheet sheet, Vector2 at, float grown, double now, float pixel, float shade)
    {
        Rectangle source = grown < 1f ? sheet.Birth((int)(grown * CloudSheet.BirthFrames)) : sheet.Breath((int)(now / 230));
        var corner = new Vector2(MathF.Round(at.X - source.Width * pixel / 2f), MathF.Round(at.Y - source.Height * pixel / 2f));
        b.Draw(sheet.Texture, corner + new Vector2(pixel, pixel * 2f), source, Color.Black * (shade * grown), 0f, Vector2.Zero, pixel, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, corner, source, Color.White, 0f, Vector2.Zero, pixel, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ the words
    /// <summary>A cloud with words unfolds at their side: when something changes, and while the mouse is over them.</summary>
    private static void Tell(SpriteBatch b, Friend friend, double now, float past, float size)
    {
        bool speaks = friend.Gone < 0 && (friend.Over != Part.None || now < friend.Tells && now - friend.Born > BirthMs * 0.8);
        friend.Unfolded = Math.Clamp(friend.Unfolded + (speaks ? past : -past) / 190f, 0f, 1f);
        if (speaks && friend.Told != (friend.Over == Part.None ? Part.Person : friend.Over))
        {
            friend.Told = friend.Over == Part.None ? Part.Person : friend.Over;
            friend.Unfolded = Math.Min(friend.Unfolded, 0.45f);
        }
        if (friend.Unfolded <= 0f)
            return;

        // the text is only written again when something of it changes
        int stamp = HashCode.Combine(friend.Told, friend.State, friend.Lit, friend.Items, friend.WishDone ? 1 : friend.Big ? 2 : 3, friend.Wish?.Key, friend.Who.currentLocation?.Name, Game1.currentLocation?.Name);
        if (friend.Words == null || !ReferenceEquals(friend.WordsFont, Game1.smallFont) || stamp != friend.Stamp)
        {
            friend.WordsFont = Game1.smallFont;
            friend.Words = CloudText.Fit(Game1.smallFont, TextOf(friend, friend.Told), Math.Min(330, PhoneScreen.View(size).X / 3));
            friend.Stamp = stamp;
        }
        CloudText words = friend.Words;
        var body = new Point(((int)(words.Width / Pixel) + 9) / 3 * 3, ((int)(words.Height / Pixel) + 7) / 2 * 2);
        CloudSheet sheet = CloudSpeech.SheetFor(body, friend.Clouds, 1);

        Vector2 from = friend.At + (friend.Big ? new Vector2(74f, 14f) : new Vector2(58f, 18f));
        if (friend.Told == Part.Wish)
            from = friend.At + (friend.Big ? new Vector2(88f, -31f) : new Vector2(70f, -21f));
        var at = new Vector2(from.X + 12f + body.X * Pixel / 2f + CloudSheet.Margin, from.Y);
        // under the row of tools when it is up here, and never out of the screen
        float half = body.Y * Pixel / 2f + 14f;
        at.Y = Math.Clamp(at.Y, half + 2f, PhoneScreen.View(size).Y - half - 2f);
        int row = (int)(at.Y - half), left = (int)(at.X - body.X * Pixel / 2f);
        at.Y = Math.Max(at.Y, (PhoneScreen.IsPhone ? PhoneScreen.BelowTools(row, left, body.X * Pixel, size) : HudCorner.BelowToolbar(row, left, body.X * Pixel)) + half);

        CloudInk ink = CloudMoods.Ink(friend.Clouds);
        DrawCloud(b, sheet, at, friend.Unfolded, now, Pixel, 0.18f);
        if (friend.Unfolded > 0.62f)
            words.Draw(b, at, ink.Text * ((friend.Unfolded - 0.62f) / 0.38f));
    }

    private static string TextOf(Friend friend, Part part)
    {
        CompanionMiniHudService texts = CompanionMiniHudService.Instance;
        switch (part)
        {
            case Part.Wish when friend.Wish is { } wish:
                return friend.WishDone ? texts.ResolveCachedText("sky.wish.done") : I18n.Get("sky.wish", new { wish = wish.Text });
            case Part.Stars when friend.Lit >= DuoModule.Stars:
                return PhoneScreen.IsPhone ? texts.ResolveCachedText("card.ready.phone") : I18n.Get("card.ready", new { key = DuoModule.KeyName() });
            case Part.Stars:
                return I18n.Get("card.stars", new { count = friend.Lit, total = DuoModule.Stars });
            case Part.Bag:
                return I18n.Get("card.bag", new { count = friend.Items, total = CompanionBackpackService.MaxSlots });
        }

        string state = texts.ResolveCachedText(friend.State);
        if (friend.Who.currentLocation is { } place && !ReferenceEquals(place, Game1.currentLocation))
            state += "\n" + PlaceNames.Name(place.Name);
        if (!friend.Big)
            state = (friend.Who.displayName ?? friend.Who.Name) + "\n" + state;
        return state;
    }

    // ------------------------------------------------------------------ when they are out of sight
    /// <summary>
    /// A companion of this place who is out of the screen: their head in a small cloud at the edge, and loose puffs that show
    /// the way, one more the further they are.
    /// </summary>
    internal static void PointAt(SpriteBatch b, NPC who)
    {
        Friend? friend = Find(Corners.Value, who);
        float size = PhoneScreen.CornerSize;
        (int wide, int tall) = PhoneScreen.View(size);
        if (friend == null || wide < 240 || tall < 240 || who.Sprite?.Texture == null)
            return;
        double now = Now;
        float past = (float)Math.Clamp(now - friend.PointedAt, 0, 60);
        if (now - friend.PointedAt > 300)
            friend.Pointing = 0f;
        friend.PointedAt = now;

        Vector2 there = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, who.getStandingPosition() - new Vector2(0f, 40f))) / size;
        float far = friend.Pointing > 0f ? -26f : 6f;               // it does not blink with one foot at each side of the edge
        bool hidden = there.X < -far || there.Y < -far || there.X > wide + far || there.Y > tall + far;
        friend.Pointing = Math.Clamp(friend.Pointing + (hidden ? past : -past) / 220f, 0f, 1f);
        if (friend.Pointing <= 0f)
            return;

        // where the line to them leaves the screen, and away from what the game draws at its edges
        var middle = new Vector2(wide / 2f, tall / 2f);
        Vector2 way = there - middle;
        float reach = Math.Min((middle.X - 52f) / Math.Max(1f, Math.Abs(way.X)), (middle.Y - 50f) / Math.Max(1f, Math.Abs(way.Y)));
        Vector2 at = Clear(middle + way * Math.Min(1f, reach), wide, tall, 1f / size);
        friend.PointsFrom = friend.PointsFrom == Vector2.Zero || friend.Pointing < 0.2f ? at : Vector2.Lerp(at, friend.PointsFrom, MathF.Exp(-past * 0.012f));
        at = friend.PointsFrom;
        way = there - at;
        way = way.LengthSquared() < 1f ? new Vector2(0f, 1f) : Vector2.Normalize(way);

        PhoneScreen.Open(b, size);
        CloudSheet cloud = CloudSpeech.SheetFor(new Point(18, 15), friend.Clouds, 1);
        int puffs = Vector2.Distance(who.Tile, Game1.player.Tile) switch { < 14f => 1, < 26f => 2, _ => 3 };
        for (int i = 0; i < puffs; i++)
        {
            float beat = MathF.Sin((float)now * 0.006f - i * 0.9f) * 1.6f;
            Vector2 puff = at + way * (30f + i * 10f + beat) * new Vector2(1f, 0.92f);
            Rectangle part = cloud.Tail(Math.Min(i, CloudSheet.TailPuffs - 1));
            b.Draw(cloud.Texture, new Vector2(MathF.Round(puff.X), MathF.Round(puff.Y)), part, Color.White * friend.Pointing, 0f, new Vector2(part.Width / 2f, part.Height / 2f), Pixel, SpriteEffects.None, 1f);
        }
        DrawCloud(b, cloud, at, friend.Pointing, now, Pixel, 0.18f);
        if (friend.Pointing >= 0.6f)
            DrawHead(b, friend, who, at, now);
        PhoneScreen.Close(b, size);
    }

    private static void DrawHead(SpriteBatch b, Friend friend, NPC who, Vector2 at, double now)
    {
        Rectangle head = HeadOf(friend, who);
        float hop = who.isMoving() ? MathF.Abs(MathF.Sin((float)now * 0.0085f)) * 2f : 0f;
        b.Draw(who.Sprite.Texture, new Vector2(MathF.Round(at.X - head.Width), MathF.Round(at.Y - head.Height - 1f - hop)), head, Color.White * ((friend.Pointing - 0.6f) / 0.4f), 0f, Vector2.Zero, 2f, SpriteEffects.None, 1f);
    }

    /// <summary>From the top of the hair to the chin, in the sheet of somebody. Some are taller than others, so it is measured once.</summary>
    private static Rectangle HeadOf(Friend friend, NPC who)
    {
        Texture2D sheet = who.Sprite.Texture;
        if (ReferenceEquals(sheet, friend.HeadSheet) && !friend.Head.IsEmpty)
            return friend.Head;
        Rectangle place = Rectangle.Intersect(who.getMugShotSourceRect(), sheet.Bounds);
        int top = place.Y;
        if (place.Width > 0 && place.Height > 0 && sheet.Format == SurfaceFormat.Color)
        {
            var pixels = new Color[place.Width * place.Height];
            sheet.GetData(0, place, pixels, 0, pixels.Length);
            int first = Array.FindIndex(pixels, static pixel => pixel.A > 8);
            top += first < 0 ? 0 : first / place.Width;
        }
        friend.HeadSheet = sheet;
        return friend.Head = new Rectangle(place.X, top, place.Width, Math.Max(1, Math.Min(14, sheet.Height - top)));
    }

    /// <summary>The nearest place to this point of the edge that is not behind the clock, the card, the tools or the bars.</summary>
    private static Vector2 Clear(Vector2 at, int wide, int tall, float scale)
    {
        (Rectangle clock, Rectangle signs, Rectangle star) = CloudSpeech.SignAreas(wide, scale);
        at = Beside(at, clock, wide, tall);
        at = Beside(at, CloudSpeech.BuffsArea(wide, scale), wide, tall);
        at = Beside(at, signs, wide, tall);
        at = Beside(at, star, wide, tall);
        at = Beside(at, CloudSpeech.BarsArea(wide, tall, scale), wide, tall);
        return Beside(at, CloudSpeech.ToolbarArea(wide, scale), wide, tall);
    }

    private static Vector2 Beside(Vector2 at, Rectangle taken, int wide, int tall)
    {
        if (taken.IsEmpty)
            return at;
        const float half = 34f;
        if (at.X + half <= taken.X || at.X - half >= taken.Right || at.Y + half <= taken.Y || at.Y - half >= taken.Bottom)
            return at;
        // the shortest way out that stays on the screen
        float left = at.X + half - taken.X, right = taken.Right - at.X + half, up = at.Y + half - taken.Y, down = taken.Bottom - at.Y + half;
        if (at.X - left < half) left = float.MaxValue;
        if (at.X + right > wide - half) right = float.MaxValue;
        if (at.Y - up < half) up = float.MaxValue;
        if (at.Y + down > tall - half) down = float.MaxValue;
        float least = Math.Min(Math.Min(left, right), Math.Min(up, down));
        if (least == float.MaxValue)
            return at;
        return least == left ? at - new Vector2(left, 0f) : least == right ? at + new Vector2(right, 0f) : least == up ? at - new Vector2(0f, up) : at + new Vector2(0f, down);
    }

    // ------------------------------------------------------------------ touching them
    private static Part PartAt(Friend friend, int x, int y)
    {
        if (friend.Gone >= 0 || friend.Open < 1f)
            return Part.None;
        if (PhoneScreen.IsPhone)
            return PartForFinger(friend, x, y);
        if (friend.WishBox.Contains(x, y))
            return Part.Wish;
        if (friend.BagBox.Contains(x, y))
            return Part.Bag;
        if (friend.StarBox.Contains(x, y))
            return Part.Stars;
        return friend.Body.Contains(x, y) ? Part.Person : Part.None;
    }

    /// <summary>A finger is wider than a mouse: small things can be touched around them too, and between two of them the nearest answers.</summary>
    private static Part PartForFinger(Friend friend, int x, int y)
    {
        Part best = Part.None;
        float least = float.MaxValue;
        Try(friend.Body, Part.Person);
        Try(friend.WishBox, Part.Wish);
        Try(friend.BagBox, Part.Bag);
        if (friend.Lit >= DuoModule.Stars)
        {
            Try(friend.StarBox, Part.Stars);
            Try(friend.StrikeBox, Part.Stars);
        }
        return best;

        void Try(Rectangle thing, Part part)
        {
            if (thing.IsEmpty)
                return;
            // 0 in the middle of the thing and 1 where the finger does not reach it any more
            float dx = Math.Abs(x - thing.Center.X) * 2f / Math.Max(thing.Width, PhoneScreen.Finger), dy = Math.Abs(y - thing.Center.Y) * 2f / Math.Max(thing.Height, PhoneScreen.Finger);
            float far = Math.Max(dx, dy);
            if (far <= 1f && far < least)
                (least, best) = (far, part);
        }
    }

    /// <summary>Whether something of the card is under this point of the screen, in pixels of the interface.</summary>
    internal static bool IsOver(int x, int y)
    {
        Corner corner = Corners.Value;
        if (Now - corner.Last > 200)
            return false;
        float size = PhoneScreen.CornerSize;
        (x, y) = (PhoneScreen.In(x, size), PhoneScreen.In(y, size));
        foreach (Friend friend in corner.Friends)
        {
            if (PartAt(friend, x, y) != Part.None)
                return true;
        }
        return false;
    }

    /// <summary>True when the click was for somebody in the corner. The point is in pixels of the interface.</summary>
    internal static bool Touch(int x, int y)
    {
        Corner corner = Corners.Value;
        if (Now - corner.Last > 200)
            return false;
        float size = PhoneScreen.CornerSize;
        (x, y) = (PhoneScreen.In(x, size), PhoneScreen.In(y, size));
        foreach (Friend friend in corner.Friends)
        {
            Part part = PartAt(friend, x, y);
            if (part == Part.None)
                continue;
            switch (part)
            {
                case Part.Wish when friend.WishDone:
                    Game1.playSound("smallSelect");
                    SkyMenu.Open(friend.Who.Name);
                    return true;
                case Part.Wish when SkyMoments.AskAbout(friend.Who):
                    Game1.playSound("dwop");
                    friend.Hop = 3f;
                    return true;
                case Part.Bag:
                    CompanionBackpackService.Instance.OpenBackpack(friend.Who, Game1.player);
                    return true;
                case Part.Stars when friend.Lit >= DuoModule.Stars:
                    DuoModule.Press();
                    return true;
            }
            NpcActionExecutor.Instance.ShowFollowerActionMenu(friend.Who, Game1.player);
            return true;
        }
        return false;
    }
}
