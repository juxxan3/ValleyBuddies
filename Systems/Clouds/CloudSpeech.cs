using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// Words above a head, as a living cloud: it swells out of the speaker's mouth, breathes while it is read, trails a little
/// behind whoever walks, carries the weather of what is being said, and comes apart in puffs when it is over.
/// </summary>
internal static class CloudSpeech
{
    /// <summary>How long the end of a line lasts in the game: the puffs drift apart during it.</summary>
    internal const int FarewellMs = 500;

    /// <summary>Room for the loose puffs between the cloud and the head, in world pixels.</summary>
    internal const int TailRoom = 58;

    private const int BirthFrameMs = 48;
    private const int BreathFrameMs = 260;
    private const int WordsWaitMs = 190;
    private const int LongestWaitMs = 400;          // for the cloud to be painted before it is born
    private const int HeadStartMs = BirthFrameMs * 3;
    private const double CoveredForMs = 260, StaysForMs = 900;      // before it looks for a better place, and between two moves

    /// <summary>The crown of a cloud is taller than its belly, so the middle that one sees is this much higher, in world pixels.</summary>
    private const float CrownLift = 6f;

    private sealed class Life
    {
        public string Text = string.Empty;
        public string[] Lines = Array.Empty<string>();
        public float[] Widths = Array.Empty<float>();
        public float LineHeight, FirstLine;
        public int Letters;
        public CloudSheet? Sheet;
        public CloudMood Mood;
        public double Born, LastDrawn;
        public Vector2 At;
        public Rectangle Goal;              // where it is going to rest, on the map
        public bool Placed, Popped, Waits;
        public CloudSheet? Before;          // the cloud of the words before these, that is still there
        public double CoveredFor, MovedAt;
        public int Moves;
        public float Side;
        public int Shown = -1, ShownLine = -1;
        public readonly StringBuilder Partial = new();
        public Rectangle Box;
        public int LastTimer;
        public float Sight = 1f;
        public Point Seat;
    }

    private static readonly PerScreen<Dictionary<NPC, Life>> LivesPerScreen = new(() => new Dictionary<NPC, Life>(ReferenceEqualityComparer.Instance as IEqualityComparer<NPC>));
    private static readonly Dictionary<NPC, (string Text, CloudMood Mood)> Began = new(ReferenceEqualityComparer.Instance as IEqualityComparer<NPC>);

    private readonly record struct SheetKey(int Width, int Height, CloudMood Mood, int Variant);
    private static readonly Dictionary<SheetKey, (CloudSheet Sheet, double Used)> Sheets = new();
    private static readonly List<SheetKey> OldSheets = new();
    private static readonly List<NPC> OldLives = new();

    internal static bool Enabled => TogetherOptions.Current.LivingClouds;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    // ------------------------------------------------------------------ the life of a line
    /// <summary>A line starts: this is the only moment when the reason behind it is known.</summary>
    internal static void Begin(NPC speaker, string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return;
        if (!TalkAmount.LetsBegin(speaker))
        {
            speaker.clearTextAboveHead();
            NpcChatEcho.Hush(speaker);
            return;
        }
        if (LivesPerScreen.Value.TryGetValue(speaker, out Life? life))
        {
            if (IsSaying(speaker, rawText, life))
            {
                // somebody asked for the same words again: they stay a little longer, and the cloud is not born a second time
                life.LastTimer = BubbleBreathingDirector.TimeLeft(speaker);
                return;
            }
            life.Text = string.Empty;       // the same words after a while are a new cloud
        }
        Began[speaker] = (rawText, CloudMoods.Read(speaker, rawText));
    }

    /// <summary>Whether these very words are over that head right now.</summary>
    internal static bool IsSaying(NPC speaker, string rawText) => LivesPerScreen.Value.TryGetValue(speaker, out Life? life) && IsSaying(speaker, rawText, life);

    private static bool IsSaying(NPC speaker, string rawText, Life life)
        => life.Text.Length > 0 && !life.Popped && life.LastTimer > FarewellMs && Now - life.LastDrawn < 200
            && Began.TryGetValue(speaker, out var before) && string.Equals(before.Text, rawText, StringComparison.Ordinal);

    /// <summary>The space the cloud needs for these words, puffs included, in world pixels.</summary>
    internal static Point SizeFor(float textWidth, float textHeight)
    {
        Point body = BodyFor(textWidth, textHeight);
        return new Point((body.X + 10) * CloudSheet.Pixel, (body.Y + 9) * CloudSheet.Pixel);
    }

    /// <summary>The places of the other clouds, on the screen. Only used while one of them is looking for its own.</summary>
    private static readonly PerScreen<List<Rectangle>> Taken = new(() => new List<Rectangle>(8));
    private static readonly int[] Heights = { 0, -28, -56, -88, -124, -164, 28, 60, 96, 140, 200, 260, 330, 400 };

    /// <summary>
    /// The nearest free place for a cloud: over the head when it can, a little to one side when somebody else is talking there
    /// or the screen ends, and over the face of its own speaker only when nothing else is left. Once it has a place it stays
    /// there while its words last: it only moves when something has really been covered for a moment.
    /// </summary>
    private static Rectangle Place(NPC speaker, Life life, Point size, Vector2 head, int viewWidth, int viewHeight)
    {
        double time = Now;
        List<Rectangle> taken = Taken.Value;
        taken.Clear();
        foreach (var pair in LivesPerScreen.Value)
        {
            if (!ReferenceEquals(pair.Value, life) && pair.Value.Placed && time - pair.Value.LastDrawn < 100)
                taken.Add(new Rectangle(pair.Value.Goal.X - Game1.viewport.X, pair.Value.Goal.Y - Game1.viewport.Y, pair.Value.Goal.Width, pair.Value.Goal.Height));
        }

        const int margin = 12, step = 28;
        int homeX = (int)MathF.Round(head.X - size.X / 2f), homeY = (int)MathF.Round(head.Y) - TailRoom - size.Y;
        int maxX = Math.Max(margin, viewWidth - size.X - margin), maxY = Math.Max(margin, viewHeight - size.Y - margin);
        // the little face of an emote floats over the hair, and the words leave it its place
        var face = speaker.IsEmoting ? new Rectangle((int)head.X - 34, (int)head.Y - 98, 68, 152) : new Rectangle((int)head.X - 26, (int)head.Y - 2, 52, 56);
        Vector2 me = Game1.player.getLocalPosition(Game1.viewport);
        var myFace = new Rectangle((int)me.X + 2, (int)me.Y - 68, 60, 112);
        (Rectangle clock, Rectangle signs, Rectangle star) = SignAreas(viewWidth, SignScale);
        Rectangle bars = BarsArea(viewWidth, viewHeight, SignScale), tools = ToolbarArea(viewWidth, SignScale), buffs = BuffsArea(viewWidth, SignScale);
        (Rectangle board, Rectangle rules, Rectangle busy) = Games.GameHost.Areas(viewWidth, viewHeight, SignScale);

        Rectangle BoxAt(int dx, int dy) => new(Math.Clamp(homeX + dx, margin, maxX), Math.Clamp(homeY + dy, margin, maxY), size.X, size.Y);
        float Far(Rectangle box, int dx, int dy) => Math.Abs(box.X - homeX) + Math.Abs(box.Y - homeY) * (box.Y < homeY ? 0.9f : 1.5f) + (Math.Abs(dx) + Math.Abs(dy)) * 0.02f;
        float Covers(Rectangle box)
        {
            float cost = 0f;
            if (box.Intersects(face))
                cost += 900f;
            if (box.Intersects(myFace))
                cost += 170f;
            if (box.Intersects(clock) || box.Intersects(signs) || box.Intersects(bars) || box.Intersects(tools))
                cost += 420f;
            if (box.Intersects(buffs))
                cost += 260f;
            if (box.Intersects(board) || box.Intersects(rules))
                cost += 700f;
            if (box.Intersects(busy))
                cost += 520f;
            if (box.Intersects(star))
                cost += 760f;
            foreach (Rectangle other in taken)
            {
                if (other.Intersects(box))
                    cost += 1500f;
            }
            return cost;
        }

        float enough = float.MaxValue;
        Rectangle here = BoxAt(life.Seat.X, life.Seat.Y);
        if (life.Placed)
        {
            float covers = Covers(here);
            life.CoveredFor = covers > 0f ? life.CoveredFor + Math.Clamp(time - life.LastDrawn, 0, 60) : 0;
            if (covers <= 0f || life.CoveredFor < CoveredForMs || time - life.MovedAt < StaysForMs * (1 + life.Moves))
                return here;
            enough = covers + Far(here, life.Seat.X, life.Seat.Y) - 60f;        // a place that is hardly better is not worth the way
        }

        var best = new Rectangle(Math.Clamp(homeX, margin, maxX), Math.Clamp(homeY, margin, maxY), size.X, size.Y);
        Point bestSeat = Point.Zero;
        float bestCost = float.MaxValue;
        int sides = (size.X / 2 + (busy.IsEmpty ? 64 : busy.Width / 2 + 40)) / step;
        foreach (int dy in Heights)
        {
            for (int s = -sides; s <= sides; s++)
            {
                int dx = s * step;
                Rectangle box = BoxAt(dx, dy);
                float cost = Far(box, dx, dy);
                if (life.Placed)
                    cost += (Math.Abs(box.X - here.X) + Math.Abs(box.Y - here.Y)) * 0.35f;      // and the shorter the way, the better
                if (cost >= bestCost)
                    continue;
                cost += Covers(box);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = box;
                    bestSeat = new Point(dx, dy);
                }
            }
        }

        if (bestCost >= enough)
        {
            life.CoveredFor = 0;
            return here;
        }
        (life.Seat, life.CoveredFor, life.MovedAt, life.Moves) = (bestSeat, 0, life.Placed ? time : 0, life.Placed ? life.Moves + 1 : 0);
        return best;
    }

    /// <summary>How many pixels of the world a pixel of the signs takes. For what is drawn among the signs themselves it is 1.</summary>
    private static float SignScale => Game1.options.uiScale / Math.Max(0.1f, Game1.options.zoomLevel);

    /// <summary>
    /// The clock with the money, the signs of the other corner and the one of a new star: they are over the world, and a cloud
    /// behind them cannot be read.
    /// </summary>
    internal static (Rectangle Clock, Rectangle Signs, Rectangle Star) SignAreas(int viewWidth, float scale)
    {
        if (!Game1.displayHUD || Game1.eventUp || Game1.game1.takingMapScreenshot)
            return (Rectangle.Empty, Rectangle.Empty, Rectangle.Empty);
        int width = (int)(304 * scale);
        Point signs = HudCorner.GetTakenCorner();
        Rectangle star = StarBirth.SignArea;
        if (!star.IsEmpty)
            star = new Rectangle((int)((star.X - 20) * scale), 0, (int)((star.Width + 40) * scale), (int)(Math.Max(0, star.Bottom + 14) * scale));      // up to the edge of the screen
        return (new Rectangle(viewWidth - width, 0, width, (int)(256 * scale)), new Rectangle(0, 0, (int)(signs.X * scale), (int)(signs.Y * scale)), star);
    }

    /// <summary>Where the bars of energy and health stand.</summary>
    internal static Rectangle BarsArea(int viewWidth, int viewHeight, float scale)
    {
        if (!Game1.displayHUD || Game1.eventUp || Game1.game1.takingMapScreenshot)
            return Rectangle.Empty;
        float tall = 256f + (Game1.player.MaxStamina - 270) * 0.625f;
        if (DevicePieces.ShowsHealth)
            tall = Math.Max(tall, 256f + Game1.player.maxHealth - 100);
        int width = (int)((DevicePieces.ShowsHealth ? 128 : 72) * scale), height = (int)(tall * scale);
        return new Rectangle(viewWidth - width, viewHeight - height, width, height);
    }

    /// <summary>The pictures of what the farmer has eaten, drunk or been blessed with, in rows of five at the left of the clock.</summary>
    internal static Rectangle BuffsArea(int viewWidth, float scale)
    {
        int many = Game1.displayHUD && !Game1.eventUp && !Game1.game1.takingMapScreenshot ? DevicePieces.BuffsShown : 0;
        if (many == 0)
            return Rectangle.Empty;
        int width = (int)(Math.Min(5, many) * 72 * scale);
        return new Rectangle(viewWidth - (int)(332 * scale) - width, 0, width, (int)((8 + (many + 4) / 5 * 72) * scale));
    }

    /// <summary>Where the row of tools stands today, up or down.</summary>
    internal static Rectangle ToolbarArea(int viewWidth, float scale)
    {
        if (!Game1.displayHUD || Game1.eventUp || Game1.game1.takingMapScreenshot)
            return Rectangle.Empty;
        if (PhoneScreen.IsPhone)
        {
            Rectangle tools = DevicePieces.PhoneTools();
            return new Rectangle((int)(tools.X * scale), (int)(tools.Y * scale), (int)(tools.Width * scale), (int)(tools.Height * scale));
        }
        for (int i = 0; i < Game1.onScreenMenus.Count; i++)
        {
            // the game keeps the lower edge of it, and draws it over that
            if (Game1.onScreenMenus[i] is StardewValley.Menus.Toolbar toolbar)
                return new Rectangle((int)(viewWidth / 2f - 400f * scale), (int)((toolbar.yPositionOnScreen - 104) * scale), (int)(800f * scale), (int)(100f * scale));
        }
        return Rectangle.Empty;
    }

    /// <summary>Whether something small would be seen here: inside the screen, and not behind what the game draws over the world.</summary>
    internal static bool IsClear(Vector2 at, int viewWidth, int viewHeight)
    {
        var box = new Rectangle((int)at.X - 48, (int)at.Y - 34, 96, 68);
        if (box.X < 0 || box.Y < 0 || box.Right > viewWidth || box.Bottom > viewHeight)
            return false;
        float scale = SignScale;
        (Rectangle clock, Rectangle signs, Rectangle star) = SignAreas(viewWidth, scale);
        return !box.Intersects(clock) && !box.Intersects(signs) && !box.Intersects(star) && !box.Intersects(BarsArea(viewWidth, viewHeight, scale)) && !box.Intersects(ToolbarArea(viewWidth, scale)) && !box.Intersects(BuffsArea(viewWidth, scale));
    }

    private static Point BodyFor(float textWidth, float textHeight)
    {
        int w = (int)MathF.Ceiling(textWidth / CloudSheet.Pixel) + 5, h = (int)MathF.Ceiling(textHeight / CloudSheet.Pixel) + 3;
        return new Point(Math.Max(14, (w + 2) / 3 * 3), Math.Max(10, (h + 1) / 2 * 2));
    }

    /// <summary>A painted cloud of this size, in painted pixels. Those nobody draws for a while are thrown away.</summary>
    internal static CloudSheet SheetFor(Point body, CloudMood mood, int variant)
    {
        var key = new SheetKey(body.X, body.Y, mood, variant);
        if (!Sheets.TryGetValue(key, out var found) || found.Sheet.IsGone)
            found.Sheet = new CloudSheet(body.X, body.Y, CloudMoods.Ink(mood), HashCode.Combine(body.X, body.Y, variant) & 0x7FFFFFFF);
        Sheets[key] = (found.Sheet, Now);
        return found.Sheet;
    }

    private static Life LifeOf(NPC speaker, string text, SpriteFont font, float scale, Vector2 size, int timer)
    {
        var lives = LivesPerScreen.Value;
        if (!lives.TryGetValue(speaker, out Life? life))
            lives[speaker] = life = new Life();

        bool again = timer > life.LastTimer + 250;
        life.LastTimer = timer;
        if (!again && life.Sheet is { IsGone: false } && string.Equals(life.Text, text, StringComparison.Ordinal))
            return life;

        bool talking = Now - life.LastDrawn < 200 && life.Placed;
        life.Text = text;
        life.Lines = text.Split('\n');
        life.Widths = new float[life.Lines.Length];
        life.Letters = 0;
        for (int i = 0; i < life.Lines.Length; i++)
        {
            life.Lines[i] = life.Lines[i].TrimEnd('\r', ' ');
            life.Widths[i] = font.MeasureString(life.Lines[i]).X * scale;
            life.Letters += life.Lines[i].Length;
        }
        life.LineHeight = font.LineSpacing * scale;
        // what has to be in the middle are the letters, not the empty space that the font leaves over them
        (float top, float bottom) = CloudText.LettersOf(font, life.Lines);
        life.FirstLine = ((top + bottom) * scale + life.LineHeight * (life.Lines.Length - 1)) / -2f;
        life.Mood = Began.TryGetValue(speaker, out var began) ? began.Mood : CloudMoods.Read(speaker, text);
        life.Before = talking && !life.Popped ? life.Sheet : null;
        life.Sheet = SheetFor(BodyFor(size.X, size.Y), life.Mood, (text.Length + speaker.Name.Length) % 3);
        life.Born = Now;
        life.Waits = true;
        life.Shown = life.ShownLine = -1;
        life.Partial.Clear();
        life.Popped = false;
        life.Moves = 0;
        life.Placed = talking;
        return life;
    }

    // ------------------------------------------------------------------ drawing
    private readonly record struct Waiting(NPC Speaker, string Text, SpriteFont Font, float Scale, Vector2 TextSize, Vector2 Head, int Timer, float Opacity, int ViewWidth, int ViewHeight);

    private static readonly PerScreen<List<Waiting>> Lines = new(() => new List<Waiting>(8));

    /// <summary>
    /// Takes the line of one speaker; <paramref name="head"/> is the top of the hair on the screen. The clouds are drawn all
    /// together once the light of the night is on the world, so the dark never puts them out.
    /// </summary>
    internal static void Show(SpriteBatch b, NPC speaker, string text, SpriteFont font, float scale, Vector2 textSize, Vector2 head, int timer, float opacity, int viewWidth, int viewHeight)
    {
        if (Duo.DuoModule.Holds(speaker.Name) || Duo.DuoShow.Has(speaker.Name))
            return;                                         // nobody makes small talk in the middle of a strike
        var line = new Waiting(speaker, text, font, scale, textSize, Games.GameHost.HeadInScene(speaker) ?? head, timer, opacity, viewWidth, viewHeight);
        if (Game1.game1.takingMapScreenshot)
            Draw(b, line);
        else
            Lines.Value.Add(line);
    }

    /// <summary>Draws the lines of this frame.</summary>
    internal static void Flush(SpriteBatch b)
    {
        List<Waiting> lines = Lines.Value;
        for (int i = 0; i < lines.Count; i++)
        {
            if (Games.GameHost.Hears(lines[i].Speaker))
                Draw(b, lines[i]);
        }
        lines.Clear();
    }

    private static void Draw(SpriteBatch b, Waiting line)
    {
        (NPC speaker, string text, SpriteFont font, float scale, Vector2 textSize, Vector2 head, int timer, float opacity, int viewWidth, int viewHeight) = line;
        Life life = LifeOf(speaker, text, font, scale, textSize, timer);

        // a voice from somebody who is not on the screen is read in the chat, not in a cloud that hangs from nobody
        bool inSight = head.X > -24f && head.X < viewWidth + 24f && head.Y > -72f && head.Y < viewHeight + 24f && !SignAreas(viewWidth, SignScale).Star.Contains((int)head.X, Math.Max(0, (int)head.Y));
        if (!inSight && (life.Sight <= 0f || !life.Placed))
        {
            life.Sight = 0f;
            life.Placed = false;
            life.LastDrawn = Now;
            return;
        }
        life.Sight = life.Placed ? Math.Clamp(life.Sight + (inSight ? 1f : -1f) * (float)Math.Clamp(Now - life.LastDrawn, 0, 60) / 220f, 0f, 1f) : 1f;
        opacity *= life.Sight;

        double now = Now;
        CloudSheet sheet = life.Sheet!;
        if (life.Waits)
        {
            // it is painted aside, and it is not born until there is nothing left to paint
            if (!sheet.IsReady && now - life.Born < LongestWaitMs)
            {
                if (life.Before is not { IsGone: false } before)
                    return;
                sheet = before;
            }
            else
            {
                // after other words of the same person the cloud only changes: it does not begin again from nothing
                (life.Waits, life.Born) = (false, life.Before != null ? now - HeadStartMs : now);
                life.Before = null;
            }
        }

        Rectangle box = Place(speaker, life, SizeFor(textSize.X, textSize.Y), head, viewWidth, viewHeight);
        Color paper = DevicePieces.IsLit && life.Mood != CloudMood.Night ? new Color(226, 226, 242) : Color.White;
        float past = (float)Math.Clamp(now - life.LastDrawn, 0, 60);
        life.LastDrawn = now;

        // the wheel is a private talk: what is said around it waits behind
        if (Game1.activeClickableMenu is CloudWheelMenu wheel)
        {
            opacity *= 1f - wheel.Open;
            if (opacity < 0.02f)
                return;
        }

        // where it is: always a little late, like anything that floats
        var camera = new Vector2(Game1.viewport.X, Game1.viewport.Y);
        Vector2 goal = new Vector2(box.X, box.Y) + camera;
        if (!life.Placed || Vector2.DistanceSquared(goal, life.At) > 220f * 220f)
            life.At = goal;
        else
            life.At += (goal - life.At) * (1f - MathF.Exp(-past * 0.011f));
        life.Placed = true;
        life.Goal = new Rectangle((int)goal.X, (int)goal.Y, box.Width, box.Height);

        int age = life.Waits ? BirthFrameMs * CloudSheet.BirthFrames : (int)(now - life.Born);
        float sway = MathF.Sin((float)now * 0.0016f + speaker.Name.Length) * 2f;
        if (life.Mood == CloudMood.Breeze)
            sway += MathF.Sin((float)now * 0.0031f) * 3f - 2f;
        Vector2 corner = life.At - camera + new Vector2(0f, sway);
        life.Box = new Rectangle((int)corner.X + (int)camera.X, (int)corner.Y + (int)camera.Y, box.Width, box.Height);

        // the painted frame is larger than the space it keeps: center one on the other
        var frameAt = new Vector2(
            MathF.Round(corner.X + (box.Width - sheet.FrameWidth * CloudSheet.Pixel) / 2f),
            MathF.Round(corner.Y + (box.Height - sheet.FrameHeight * CloudSheet.Pixel) / 2f));

        bool leaving = timer < FarewellMs;
        float gone = leaving ? Math.Clamp((FarewellMs - timer) / 400f, 0f, 1f) : 0f;
        int birth = age / BirthFrameMs;
        Rectangle source = leaving
            ? sheet.Farewell((int)(gone * CloudSheet.FarewellFrames))
            : birth < CloudSheet.BirthFrames ? sheet.Birth(birth) : sheet.Breath(age / BreathFrameMs);
        float strength = opacity * (leaving ? 1f - gone * gone * 0.85f : 1f);
        float grown = Math.Clamp(age / (float)(BirthFrameMs * CloudSheet.BirthFrames), 0f, 1f) * (leaving ? 1f - gone : 1f);
        var inner = new Rectangle((int)frameAt.X + CloudSheet.Margin * CloudSheet.Pixel, (int)frameAt.Y + CloudSheet.Margin * CloudSheet.Pixel, sheet.BodyWidth * CloudSheet.Pixel, sheet.BodyHeight * CloudSheet.Pixel);

        CloudWeather.Behind(b, life.Mood, inner, grown, strength, now);
        b.Draw(sheet.Texture, frameAt + new Vector2(4f, 8f), source, Color.Black * (0.13f * strength), 0f, Vector2.Zero, CloudSheet.Pixel, SpriteEffects.None, 1f);
        if (!speaker.IsEmoting || inner.Bottom + 6f >= head.Y)
            DrawTail(b, sheet, life, inner, (int)MathF.Round(sway), head, age, leaving ? gone : 0f, paper * strength, now);
        b.Draw(sheet.Texture, frameAt, source, paper * strength, 0f, Vector2.Zero, CloudSheet.Pixel, SpriteEffects.None, 1f);

        if (age >= WordsWaitMs && !life.Waits)
            DrawWords(b, speaker, life, font, scale, inner, age - WordsWaitMs, opacity * (leaving ? Math.Max(0f, 1f - gone * 2.2f) : 1f));
        CloudWeather.InFront(b, life.Mood, inner, grown, strength, now, speaker.Name.Length);
        if (life.Popped && leaving)
            CloudWeather.Burst(b, life.Mood, inner, gone, opacity);
    }

    private static void DrawTail(SpriteBatch b, CloudSheet sheet, Life life, Rectangle inner, int sway, Vector2 head, int age, float gone, Color paper, double now)
    {
        // it leaves the cloud a little to one side and curls in towards the mouth. It only changes sides when the cloud has clearly gone to the other one
        float aside = inner.Center.X - head.X;
        if (life.Side == 0f || age < 60)
            life.Side = aside is > -6f and < 6f ? (inner.Width / CloudSheet.Pixel % 2 == 0 ? 1f : -1f) : Math.Sign(aside);
        else if (aside * life.Side < -40f)
            life.Side = -life.Side;
        float side = life.Side;
        Vector2 from, mouth;
        if (inner.Bottom - sway + 6f < head.Y)
        {
            from = new Vector2(Math.Clamp(head.X + side * 32f, inner.Left + 14f, inner.Right - 14f), inner.Bottom + 28f);
            mouth = head + new Vector2(side * 4f, 2f);
        }
        else if (head.X < inner.Left - 40f || head.X > inner.Right + 40f)
        {
            // the cloud is beside the speaker
            from = new Vector2(side > 0f ? inner.Left - 28f : inner.Right + 28f, Math.Clamp(head.Y + 10f, inner.Top + 8f, inner.Bottom - 8f));
            mouth = head + new Vector2(side * 24f, 34f);
            // with you in between, the puffs go over the hair and not across your face
            Vector2 me = Game1.player.getLocalPosition(Game1.viewport);
            float mine = me.X + 32f;
            if (me.Y - 68f < mouth.Y && me.Y + 40f > from.Y && mine > Math.Min(from.X, mouth.X) - 34f && mine < Math.Max(from.X, mouth.X) + 34f)
            {
                from.Y = Math.Min(from.Y, me.Y - 92f);
                mouth = head + new Vector2(side * 10f, -10f);
            }
        }
        else
        {
            return;
        }
        if (Vector2.DistanceSquared(from, mouth) > 150f * 150f)
            return;                     // too far away for three little puffs

        for (int i = 0; i < CloudSheet.TailPuffs; i++)
        {
            // the one next to the mouth comes out first
            if (age < (CloudSheet.TailPuffs - 1 - i) * 55 || gone > 0.25f + i * 0.2f)
                continue;
            float along = i * 0.46f;
            var at = new Vector2(MathHelper.Lerp(from.X, mouth.X, along * along), MathHelper.Lerp(from.Y, mouth.Y, along));
            at.X += MathF.Sin((float)now * 0.0034f + i * 1.9f) * (3f - i);
            at.Y += MathF.Cos((float)now * 0.0029f + i * 1.4f) * 2f - gone * 18f;
            Rectangle source = sheet.Tail(i);
            b.Draw(sheet.Texture, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), source, paper * (1f - gone), 0f, new Vector2(source.Width / 2f, source.Height / 2f), CloudSheet.Pixel, SpriteEffects.None, 1f);
        }
    }

    private static void DrawWords(SpriteBatch b, NPC speaker, Life life, SpriteFont font, float scale, Rectangle inner, int since, float strength)
    {
        if (strength <= 0.02f)
            return;

        int shown = life.Letters;
        if (TogetherOptions.Current.LettersOneByOne)
        {
            float each = Math.Min(30f, 1500f / Math.Max(1, life.Letters));
            shown = Math.Min(life.Letters, (int)(since / each));
        }
        if (shown != life.Shown)
        {
            if (shown < life.Letters)
                CloudVoice.Speak(speaker, shown);
            life.Shown = shown;
        }

        Color ink = CloudMoods.Ink(life.Mood).Text * strength;
        float y = inner.Y + inner.Height / 2f + life.FirstLine - CrownLift;
        int left = shown;
        for (int i = 0; i < life.Lines.Length && left > 0; i++)
        {
            string line = life.Lines[i];
            var at = new Vector2(MathF.Round(inner.X + (inner.Width - life.Widths[i]) / 2f), MathF.Round(y + i * life.LineHeight));
            if (left >= line.Length)
            {
                b.DrawString(font, line, at, ink, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
            }
            else
            {
                if (life.ShownLine != i || life.Partial.Length > left)
                {
                    life.Partial.Clear();
                    life.ShownLine = i;
                }
                while (life.Partial.Length < left)
                    life.Partial.Append(line[life.Partial.Length]);
                b.DrawString(font, life.Partial, at, ink, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
            }
            left -= line.Length;
        }
    }

    /// <summary>Whether this person has a cloud with words over the head right now.</summary>
    internal static bool IsTalking(NPC who) => LivesPerScreen.Value.TryGetValue(who, out Life? life) && Now - life.LastDrawn < 120;

    /// <summary>The sky of the cloud somebody is talking with, or nothing when they are silent.</summary>
    internal static CloudMood? MoodOf(NPC who) => LivesPerScreen.Value.TryGetValue(who, out Life? life) && Now - life.LastDrawn < 120 ? life.Mood : null;

    /// <summary>The top of the hair of somebody, on the screen.</summary>
    internal static Vector2 HeadOf(NPC who)
    {
        if (Games.GameHost.HeadInScene(who) is { } seen)
            return seen;
        Point feet = who.StandingPixel;
        Vector2 head = Game1.GlobalToLocal(new Vector2(feet.X, feet.Y - who.Sprite.SpriteHeight * 4 + 26 + who.yJumpOffset));
        return who.shouldShadowBeOffset ? head + who.drawOffset : head;
    }

    // ------------------------------------------------------------------ a cloud can be touched
    /// <summary>The speaker whose cloud is under this point of the world, if any.</summary>
    internal static NPC? At(Vector2 worldPixel)
    {
        double now = Now;
        foreach (var pair in LivesPerScreen.Value)
        {
            Life life = pair.Value;
            if (now - life.LastDrawn < 100 && !life.Popped && life.LastTimer > FarewellMs + 100 && now - life.Born > 400 && life.Box.Contains(worldPixel))
                return pair.Key;
        }
        return null;
    }

    /// <summary>Bursts it. The game's own clock of the line is moved to its farewell by the caller.</summary>
    internal static void Pop(NPC speaker)
    {
        if (LivesPerScreen.Value.TryGetValue(speaker, out Life? life))
            life.Popped = true;
    }

    // ------------------------------------------------------------------ keeping house
    /// <summary>Forgets clouds nobody has looked at for a while. Never called while drawing.</summary>
    internal static void Tidy()
    {
        double now = Now;
        OldSheets.Clear();
        foreach (var pair in Sheets)
        {
            if (now - pair.Value.Used > 25000 && !InUse(pair.Value.Sheet, now))
                OldSheets.Add(pair.Key);
        }
        foreach (SheetKey key in OldSheets)
        {
            Sheets[key].Sheet.Dispose();
            Sheets.Remove(key);
        }

        foreach (var screen in LivesPerScreen.GetActiveValues())
        {
            OldLives.Clear();
            foreach (var pair in screen.Value)
            {
                if (now - pair.Value.LastDrawn > 25000)
                    OldLives.Add(pair.Key);
            }
            foreach (NPC gone in OldLives)
            {
                screen.Value.Remove(gone);
                Began.Remove(gone);
            }
        }
    }

    private static bool InUse(CloudSheet sheet, double now)
    {
        foreach (var screen in LivesPerScreen.GetActiveValues())
        {
            foreach (Life life in screen.Value.Values)
            {
                if (ReferenceEquals(life.Sheet, sheet) && now - life.LastDrawn < 3000)
                    return true;
            }
        }
        return false;
    }

    internal static void Reset()
    {
        foreach (var kept in Sheets.Values)
            kept.Sheet.Dispose();
        Sheets.Clear();
        Began.Clear();
        LivesPerScreen.ResetAllScreens();
        CloudMoods.Forget();
        Utilities.SpokenLine.Forget();
    }
}
