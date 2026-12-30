using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// How a star is born: the ground becomes the sky under the two of them, a light comes out of each one, they turn around each
/// other until they are only one, and the new star flies away. Then a piece of the night slides from the top of the screen and
/// shows where it went.
/// </summary>
internal static class StarBirth
{
    /// <summary>What the other players are told, so they see the light too.</summary>
    public sealed class Seen
    {
        public string Who { get; set; } = string.Empty;
    }

    private const double MeetMs = 1150, RiseMs = 1250, PoolMs = 3000, SignFromMs = 1900, SignMs = 6400, FullSignMs = 11500, SlideMs = 420, ArriveMs = 1150;
    private const int Pixel = 4, PoolWide = 176, PoolTall = 104;
    private const float Unit = 1.2f;                                // squares of the art for each step of the figure, on the sign

    private sealed class Birth
    {
        public NPC Who = null!;
        public long Owner;
        public double Start;
        public SkyPage? Page;                                       // only for the player who lived it
        public SkyFigure Figure = null!;
        public int Number;
        public Vector2 Meeting, Ground;
        public bool Sang, Landed, Full;
        public Texture2D? Painting;
        public CloudText? Title, What, Count;
        public int Chimed;
    }

    private static readonly PerScreen<Birth?> Now = new();
    private static readonly PerScreen<Queue<Birth>> Waiting = new(() => new Queue<Birth>());
    private static readonly PerScreen<Rectangle> SignBox = new();

    private static double Clock => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool IsBusy => IsShining || Waiting.Value.Count > 0;

    private static bool IsShining => Now.Value is { } birth && Clock - birth.Start < LengthOf(birth);

    private static double LengthOf(Birth birth) => birth.Page == null ? MeetMs + RiseMs : SignFromMs + (birth.Full ? FullSignMs : SignMs);

    internal static void Initialize() => TogetherPost.On<Seen>("Star", (from, note) =>
    {
        NPC? who = Game1.currentLocation?.getCharacterFromName(note.Who);
        if (who != null && !IsBusy)
            Start(new Birth { Who = who, Owner = from, Figure = SkyFigure.Of(note.Who) });
    });

    /// <summary>Star number <paramref name="number"/> of this sky is born now; twelve and more are the small ones that come after.</summary>
    internal static void Begin(NPC who, SkyPage page, int number, SkyMoment moment)
    {
        SkyFigure figure = SkyFigure.Of(who.Name);
        bool full = number == SkyFigure.Full - 1, extra = number >= SkyFigure.Full;
        string name = who.displayName ?? who.Name;
        (int from, int to) = FreeTop();
        int words = Math.Clamp(to - from - SmallSkyWide - 58, 220, 360);
        string title = I18n.Get(full ? "sky.star.full" : extra ? "sky.star.extra" : IsNarrow ? "sky.title" : "sky.star.born", new { npcName = name });
        Start(new Birth
        {
            Who = who,
            Owner = Game1.player.UniqueMultiplayerID,
            Page = page,
            Figure = figure,
            Number = number,
            Full = full,
            Painting = full || extra ? SkyScene.PaintFigure(figure, Unit) : null,
            Title = CloudText.Fit(Game1.smallFont, title, words),
            What = CloudText.Fit(Game1.smallFont, SkyMoments.Capital(moment.Text), words),
            Count = CloudText.Fit(Game1.smallFont, page.Extra > 0 ? I18n.Get("sky.count.extra", new { count = page.Extra }) : I18n.Get("sky.count", new { count = page.Stars.Count, total = SkyFigure.Full }), words - 40)
        });
        TogetherPost.Send("Star", new Seen { Who = who.Name });
    }

    private static void Start(Birth birth)
    {
        if (IsShining)
        {
            Waiting.Value.Enqueue(birth);       // two wishes can come true at once: each star has its turn
            return;
        }
        Now.Value?.Painting?.Dispose();
        birth.Start = Clock;
        birth.Meeting = Middle(birth);
        birth.Ground = Feet(birth);
        if (_pool == null || _pool.IsDisposed)
            _pool = PaintPool();
        Now.Value = birth;
        LiveSound.Once("healSound", 0.35f, 1500);
    }

    internal static void Forget()
    {
        Now.Value?.Painting?.Dispose();
        Now.ResetAllScreens();
        Waiting.ResetAllScreens();
        SignBox.ResetAllScreens();
        Lit.ResetAllScreens();
        _pool?.Dispose();
        _pool = null;
    }

    // ------------------------------------------------------------------ the sky under their feet
    /// <summary>How open it is in each picture, from the first glimpse to all of it.</summary>
    private static readonly float[] Iris = { 0.26f, 0.48f, 0.66f, 0.8f, 0.9f, 0.96f, 1f };

    private static Texture2D? _pool;

    private static Vector2 Feet(Birth birth)
    {
        Vector2 hers = birth.Who.getStandingPosition();
        return Game1.GetPlayer(birth.Owner) is { } owner ? (hers + owner.getStandingPosition()) / 2f : hers;
    }

    /// <summary>
    /// For a moment the ground is the sky. It lies under everybody, so the two of them seem to float, and the light of the
    /// new star is seen at noon as well as at night.
    /// </summary>
    internal static void DrawGround(SpriteBatch b)
    {
        if (Now.Value is not { } birth || _pool is not { IsDisposed: false } pool || Game1.eventUp || !ReferenceEquals(birth.Who.currentLocation, Game1.currentLocation))
            return;
        double now = Clock, age = now - birth.Start;
        if (age is < 0 or >= PoolMs)
            return;

        birth.Ground = Vector2.Lerp(birth.Ground, Feet(birth), 0.2f);
        float open = (float)Math.Clamp(Math.Min(age / 460, (PoolMs - age) / 560), 0, 1);
        int picture = Math.Min(Iris.Length - 1, (int)(open * open * (3f - 2f * open) * Iris.Length));
        Vector2 middle = Game1.GlobalToLocal(Game1.viewport, birth.Ground - new Vector2(0f, 20f));
        middle = new Vector2(MathF.Round(middle.X), MathF.Round(middle.Y));
        b.Draw(pool, middle, new Rectangle(0, picture * PoolTall, PoolWide, PoolTall), Color.White * Math.Min(1f, open * 3f), 0f, new Vector2(PoolWide / 2f, PoolTall / 2f), Pixel, SpriteEffects.None, 0.000001f);

        for (int i = 0; i < 44; i++)
        {
            float way = SkyCanvas.Dice(i, 1, 41) * MathF.Tau, far = 0.12f + 0.8f * MathF.Sqrt(SkyCanvas.Dice(i, 2, 41));
            if (far > Iris[picture] - 0.06f)
                continue;
            float beat = 0.5f + 0.5f * MathF.Sin((float)now * (0.004f + 0.003f * SkyCanvas.Dice(i, 3, 41)) + i * 1.7f);
            Vector2 at = middle + new Vector2(MathF.Round(MathF.Cos(way) * far * PoolWide / 2f), MathF.Round(MathF.Sin(way) * far * PoolTall / 2f)) * Pixel;
            Color tone = (i % 3 == 0 ? new Color(255, 224, 150) : i % 3 == 1 ? new Color(200, 218, 255) : Color.White) * (0.35f + 0.65f * beat);
            b.Draw(Game1.staminaRect, at, null, tone, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 0.000003f);
            if (i % 5 != 0 || beat < 0.45f)
                continue;
            // the larger ones open their four rays when they shine
            Color ray = tone * 0.5f;
            foreach ((int x, int y) in Rays)
                b.Draw(Game1.staminaRect, at + new Vector2(x, y) * Pixel, null, ray, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 0.000002f);
        }
    }

    private static readonly (int X, int Y)[] Rays = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    private const string LightId = "juxxan.valleybuddies_NewStar";
    private static readonly PerScreen<bool> Lit = new();

    /// <summary>The new star lights the place while it is born: in the night, everything around shows its colors again.</summary>
    internal static void Tick()
    {
        if (Waiting.Value.Count > 0 && !IsShining && ValleyBuddies.Utilities.Moment.IsFree)
        {
            Birth next = Waiting.Value.Dequeue();
            if (ReferenceEquals(next.Who.currentLocation, Game1.currentLocation))
                Start(next);
            else
                next.Painting?.Dispose();
        }
        double age = Now.Value is { } birth && ReferenceEquals(birth.Who.currentLocation, Game1.currentLocation) && !Game1.eventUp ? Clock - birth.Start : -1;
        if (age is < 0 or >= PoolMs)
        {
            if (Lit.Value)
                Utility.removeLightSource(LightId);
            Lit.Value = false;
            return;
        }
        float open = (float)Math.Clamp(Math.Min(age / 520, (PoolMs - age) / 700), 0, 1), burst = (float)Math.Max(0, 1 - Math.Abs(age - MeetMs - 120) / 420);
        if (!Game1.currentLightSources.TryGetValue(LightId, out LightSource? light))
            Game1.currentLightSources[LightId] = light = new LightSource(LightId, LightSource.sconceLight, Vector2.Zero, 0.1f, Color.Black);
        light.position.Value = Now.Value!.Ground - new Vector2(0f, 44f);
        light.radius.Value = 0.3f + 3.4f * open + 0.9f * burst;
        Lit.Value = true;
    }

    private static Texture2D PaintPool()
    {
        var c = new SkyCanvas(PoolWide, PoolTall * Iris.Length);
        Color deep = new(10, 12, 44), blue = new(26, 32, 92), violet = new(92, 62, 154), milk = new(196, 176, 240), rim = new(150, 176, 255);
        for (int y = 0; y < PoolTall; y++)
        {
            for (int x = 0; x < PoolWide; x++)
            {
                float dx = (x + 0.5f - PoolWide / 2f) / (PoolWide / 2f), dy = (y + 0.5f - PoolTall / 2f) / (PoolTall / 2f);
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > 1f)
                    continue;
                float mist = SkyCanvas.Cloud(x / 24f, y / 13f, 51, 3), ragged = d + (SkyCanvas.Noise(x / 7f, y / 5f, 57) - 0.5f) * 0.1f;
                Color tone = Color.Lerp(Color.Lerp(deep, blue, SkyCanvas.Step(Math.Clamp(mist * 1.3f, 0f, 1f), 5, x, y)), violet, SkyCanvas.Step(Math.Clamp(d * 1.1f - 0.35f + (mist - 0.5f) * 0.9f, 0f, 1f), 5, x, y) * 0.8f);
                float road = MathF.Exp(-MathF.Pow((dy + dx * 0.5f) / 0.3f, 2f)) * Math.Clamp(mist * 2.2f - 0.8f, 0f, 1f);
                tone = Color.Lerp(tone, milk, SkyCanvas.Step(road, 6, x, y) * 0.42f);
                for (int i = 0; i < Iris.Length; i++)
                {
                    float at = ragged / Iris[i];
                    if (at >= 1f)
                        continue;
                    // solid in the middle; its edge is a line of light that breaks in squares
                    bool isRim = at > 0.93f;
                    float strength = at < 0.8f ? 1f : SkyCanvas.Step((1f - at) / 0.2f, 4, x, y);
                    if (isRim)
                        strength = Math.Max(strength, SkyCanvas.Check(x, y) > 0.45f ? 0.55f : 0f);
                    c.Mix(x, i * PoolTall + y, isRim ? rim : tone, strength);
                }
            }
        }
        return c.Bake();
    }

    // ------------------------------------------------------------------ between the two of them
    private static Vector2 HeartOf(Character someone)
    {
        Point feet = someone.StandingPixel;
        return new Vector2(feet.X, feet.Y - 58f);
    }

    private static Vector2 Middle(Birth birth)
    {
        Farmer? owner = Game1.GetPlayer(birth.Owner);
        Vector2 hers = HeartOf(birth.Who);
        return ((owner == null ? hers : (hers + HeartOf(owner)) / 2f)) - new Vector2(0f, 74f);
    }

    /// <summary>Drawn over the finished world, so the night does not put it out.</summary>
    internal static void DrawWorld(SpriteBatch b)
    {
        if (Now.Value is not { } birth || Game1.eventUp)
            return;
        double now = Clock, age = now - birth.Start;
        if (age > LengthOf(birth))
        {
            birth.Painting?.Dispose();
            Now.Value = null;
            SignBox.Value = Rectangle.Empty;
            return;
        }
        if (age > MeetMs + RiseMs || !ReferenceEquals(birth.Who.currentLocation, Game1.currentLocation))
            return;

        Farmer owner = Game1.GetPlayer(birth.Owner) ?? Game1.player;
        if (age < MeetMs)
        {
            birth.Meeting = Vector2.Lerp(birth.Meeting, Middle(birth), 0.2f);
            for (int j = 7; j >= 0; j--)
            {
                float t = (float)Math.Clamp((age - j * 26) / MeetMs, 0, 1);
                float ease = t * t * (3f - 2f * t), fade = (1f - j / 8f) * Math.Clamp(t * 5f, 0f, 1f);
                Spiral(b, HeartOf(birth.Who), birth.Meeting, ease, 0f, fade, j, now, true);
                Spiral(b, HeartOf(owner), birth.Meeting, ease, MathF.PI, fade, j, now, false);
            }
            return;
        }

        if (!birth.Sang)
        {
            birth.Sang = true;
            SkyTune.Play(birth.Figure, Math.Min(birth.Number, SkyFigure.Full - 1));
        }
        float rise = (float)((age - MeetMs) / RiseMs);
        Flash(b, birth, rise);
        float top = -90f - (Game1.GlobalToLocal(Game1.viewport, birth.Meeting).Y);
        // it takes a ribbon of the night with it, so its light is seen over the brightest sand
        for (int j = 18; j >= 0; j--)
        {
            if (rise - j * 0.02f >= 0f)
                Night(b, Way(birth, top, rise - j * 0.02f), 13 - j * 10 / 18, 0.2f * (1f - j / 19f) * Math.Min(1f, rise * 5f));
        }
        SkyInk.Shine(b, Way(birth, top, rise), SkyInk.Large, false, 0.85f, Pixel * 1.7f);
        for (int j = 16; j >= 0; j--)
        {
            float t = rise - j * 0.022f;
            if (t < 0f)
                continue;
            Vector2 local = Way(birth, top, t);
            if (j == 0)
                SkyInk.Star(b, local, SkyInk.Large, false, 1f, Pixel, now * 3, 3);
            else
                SkyInk.Star(b, local + new Vector2(SkyCanvas.Dice(j, 3, 5) * 14f - 7f, SkyCanvas.Dice(j, 4, 5) * 10f), SkyInk.Small, j % 3 == 0, 0.75f * (1f - j / 17f), j % 2 == 0 ? 3f : 2f, now, j);
        }
    }

    /// <summary>Where the new star is on its way out of the screen.</summary>
    private static Vector2 Way(Birth birth, float top, float t) =>
        Game1.GlobalToLocal(Game1.viewport, birth.Meeting + new Vector2(MathF.Sin(t * 5.2f) * 34f * (1f - t * 0.4f), top * t * t * (1.6f - 0.6f * t)));

    /// <summary>A round piece of night, some squares wide.</summary>
    private static void Night(SpriteBatch b, Vector2 at, int wide, float strength)
    {
        Color tone = new Color(48, 44, 140) * strength;
        at = new Vector2(MathF.Round(at.X / Pixel) * Pixel, MathF.Round(at.Y / Pixel) * Pixel);
        int cut = wide / 4;
        void Part(int across, int down) => b.Draw(Game1.staminaRect, new Rectangle((int)at.X - across * Pixel / 2, (int)at.Y - down * Pixel / 2, across * Pixel, down * Pixel), tone);
        Part(wide, Math.Max(1, wide - cut * 2));
        Part(Math.Max(1, wide - cut * 2), wide);
    }

    private static void Spiral(SpriteBatch b, Vector2 from, Vector2 to, float t, float phase, float fade, int tail, double now, bool cold)
    {
        float turn = phase + t * MathF.PI * 4.5f, wide = 30f * MathF.Sin(t * MathF.PI) + 6f * (1f - t);
        Vector2 at = Vector2.Lerp(from, to, t) + new Vector2(MathF.Cos(turn) * wide, MathF.Sin(turn) * wide * 0.45f);
        Vector2 local = Game1.GlobalToLocal(Game1.viewport, at);
        if (tail == 0)
            SkyInk.Shine(b, local, SkyInk.Large, cold, fade * (0.35f + 0.5f * t), Pixel);
        SkyInk.Star(b, local, tail == 0 ? SkyInk.Large : tail < 3 ? SkyInk.Medium : SkyInk.Small, cold, fade, tail == 0 ? Pixel : 3f, now, tail + (cold ? 9 : 0));
    }

    /// <summary>The moment in which both lights become one: a ring of sparks that opens.</summary>
    private static void Flash(SpriteBatch b, Birth birth, float rise)
    {
        float t = rise * 1.7f;
        if (t >= 1f)
            return;
        Vector2 middle = Game1.GlobalToLocal(Game1.viewport, birth.Meeting);
        float open = 1f - (1f - t) * (1f - t);
        for (int i = 0; i < 14; i++)
        {
            float way = i * MathF.Tau / 14f + 0.2f;
            Vector2 at = middle + new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.72f) * (18f + open * (i % 2 == 0 ? 86f : 60f));
            SkyInk.Star(b, at, SkyInk.Small, i % 2 == 0, 1f - t, i % 2 == 0 ? 4f : 3f, t * 900, i);
        }
        SkyInk.Nova(b, middle, t, 1f - t * t);
    }

    // ------------------------------------------------------------------ the sign
    private const int SmallSkyWide = (int)(SkyFigure.Wide * Unit) * Pixel, SmallSkyTall = (int)(SkyFigure.Tall * Unit) * Pixel;

    /// <summary>What is free at the top of the screen, between the cards of the companions and the clock with its marks.</summary>
    private static (int From, int To) FreeTop()
    {
        float size = PhoneScreen.Size;                              // always 1 on a computer
        int cards = PhoneScreen.In(HudCorner.GetTakenCorner().X, size), wide = PhoneScreen.View(size).X;
        return (cards > 0 ? cards + 20 : 20, wide - 304 - (IsNarrow ? 26 : 100));
    }

    private static bool IsNarrow => PhoneScreen.View(PhoneScreen.Size).X < 1180;

    /// <summary>Where the sign is on the screen, for the clouds that would end up behind it.</summary>
    internal static Rectangle SignArea => SignBox.Value;

    /// <summary>Whoever is on the sign under this point of the screen, to open their sky.</summary>
    internal static NPC? SignAt(int x, int y) => Now.Value is { Page: not null } birth && IsBusy && SignBox.Value.Contains(x, y) ? birth.Who : null;

    /// <summary>The sign goes away at once: its sky is going to be opened.</summary>
    internal static void Dismiss()
    {
        if (Now.Value is { } birth)
            birth.Start = Math.Min(birth.Start, Clock - LengthOf(birth) + SlideMs);
    }

    internal static void DrawSign(SpriteBatch b)
    {
        if (Now.Value is not { Page: { } page } birth || Game1.eventUp || Game1.activeClickableMenu != null)
        {
            SignBox.Value = Rectangle.Empty;
            return;
        }
        double now = Clock, age = now - birth.Start - SignFromMs, length = birth.Full ? FullSignMs : SignMs;
        if (age < 0 || age > length)
        {
            SignBox.Value = Rectangle.Empty;
            return;
        }

        // the size of the sign: the small sky at the left and the words at the right
        const int gap = 15;
        float words = Math.Max(birth.Title!.Width, Math.Max(birth.What!.Width, birth.Count!.Width + 44f)), rows = birth.Title.Height + birth.What.Height + birth.Count.Height + gap * 2;
        int wide = (SmallSkyWide + 26 + (int)words + 26 + 3) / 4 * 4, tall = ((int)Math.Max(SmallSkyTall + 12, rows + 42) + 3) / 4 * 4;
        (int from, int to) = FreeTop();
        float size = PhoneScreen.Size;
        int x = Math.Clamp((PhoneScreen.View(size).X - wide) / 2, Math.Min(from, to - wide), Math.Max(from, to - wide));
        int rest = PhoneScreen.IsPhone ? PhoneScreen.BelowTools(40, x, wide, size) : HudCorner.BelowToolbar(40, x, wide);
        float slide = (float)Math.Clamp(Math.Min(age, length - age) / SlideMs, 0, 1);
        slide = 1f + 1.6f * MathF.Pow(slide - 1f, 3f) + 0.6f * MathF.Pow(slide - 1f, 2f);
        float y = MathF.Round(MathHelper.Lerp(-tall - 90f, rest, slide) + MathF.Sin((float)now * 0.0019f) * 2f);
        var body = new Rectangle(x, (int)y, wide, tall);
        SignBox.Value = PhoneScreen.Out(body, size);
        PhoneScreen.Open(b, size);

        CloudSheet sheet = CloudSpeech.SheetFor(new Point(wide / 4, tall / 4), CloudMood.Night, 0);
        Rectangle source = sheet.Breath((int)(now / 190));
        Vector2 corner = new Vector2(x, y) - new Vector2(CloudSheet.Margin * 4);
        b.Draw(sheet.Texture, corner + new Vector2(4f, 10f), source, Color.Black * 0.24f, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, corner, source, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);

        var sky = new Vector2(x + 6, MathF.Round(y + (tall - SmallSkyTall) / 2f));
        DrawSmallSky(b, birth, page, sky, age, now);

        // the words
        Color ink = CloudMoods.Ink(CloudMood.Night).Text;
        float center = x + SmallSkyWide + 26 + words / 2f, at = y + (tall - rows) / 2f;
        birth.Title.Draw(b, new Vector2(center, at + birth.Title.Height / 2f), ink);
        at += birth.Title.Height + gap;
        birth.What.Draw(b, new Vector2(center, at + birth.What.Height / 2f), new Color(255, 214, 120));
        at += birth.What.Height + gap;
        // a small hand taps beside the last line: the sign can be touched
        float tap = MathF.Max(0f, MathF.Sin((float)now * 0.006f)) * 3f;
        birth.Count.Draw(b, new Vector2(center - 20f, at + birth.Count.Height / 2f), ink * 0.75f);
        b.Draw(Game1.mouseCursors, new Vector2(MathF.Round(center + birth.Count.Width / 2f - 8f), MathF.Round(at + birth.Count.Height / 2f - 16f - tap)), new Rectangle(DevicePieces.GrabCursor * 16, 0, 16, 16), Color.White, 0f, Vector2.Zero, 2f, SpriteEffects.None, 1f);
        PhoneScreen.Close(b, size);
    }

    private static Vector2 Spot(Birth birth, int star) => new(MathF.Round(birth.Figure.Stars[star].X * Unit), MathF.Round(birth.Figure.Stars[star].Y * Unit));

    /// <summary>The constellation so far, and the new star falling into its place.</summary>
    private static void DrawSmallSky(SpriteBatch b, Birth birth, SkyPage page, Vector2 corner, double age, double now)
    {
        bool landed = age >= ArriveMs;
        if (landed && !birth.Landed)
        {
            birth.Landed = true;
            if (birth.Number < SkyFigure.Full)
                SkyTune.Play(birth.Figure, birth.Number, 0.8f);
            else
                Game1.playSound("shiny4");
        }

        int count = Math.Min(page.Stars.Count, SkyFigure.Full), done = birth.Number < SkyFigure.Full ? birth.Number : count;
        double since = age - ArriveMs - 500;
        float song = birth.Full && landed ? (float)since : -1f;
        if (birth.Painting is { IsDisposed: false } painting)
        {
            float shown = birth.Full ? (float)Math.Clamp((since - 300) / 1200, 0, 1) : 0.9f;
            b.Draw(painting, corner, null, Color.White * shown, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 1f);
        }
        foreach ((int from, int to) in birth.Figure.Lines)
        {
            bool bright = from < count && to < count, isNew = from == birth.Number || to == birth.Number;
            if (!bright)
                continue;
            float shown = isNew ? (float)Math.Clamp((age - ArriveMs) / 380, 0, 1) : 1f;
            if (shown > 0f)
                SkyInk.Line(b, corner, Spot(birth, from), Spot(birth, to), Pixel, new Color(206, 220, 255) * 0.72f, shown, false);
        }
        for (int i = 0; i < SkyFigure.Full; i++)
        {
            Vector2 at = corner + (Spot(birth, i) + new Vector2(0.5f)) * Pixel;
            if (i >= count || i == birth.Number && !landed)
            {
                SkyInk.Dot(b, at - new Vector2(Pixel / 2f), new Color(200, 210, 255) * 0.5f, Pixel);
                continue;
            }
            // when it is complete, the song goes over the stars one by one
            float sung = 0f;
            if (song >= 0f)
            {
                double note = song - SkyTune.StartOf(i);
                sung = note is >= 0 and < 420 ? 1f - (float)note / 420f : 0f;
                if (note >= 0 && birth.Chimed == i)
                {
                    birth.Chimed = i + 1;
                    SkyTune.Play(birth.Figure, i, 0.9f);
                }
            }
            float pop = i == birth.Number ? Math.Max(0f, 1f - (float)(age - ArriveMs) / 420f) : 0f;
            SkyInk.Star(b, at, i == birth.Number || sung > 0f ? SkyInk.Large : Math.Min(SkyInk.SizeOf(i), SkyInk.Medium), SkyInk.IsCold(page.Stars[i].Kind), i < done || landed ? 1f : 0.8f, 3f * (1f + pop * 1.4f + sung * 0.7f), now, i);
        }

        if (landed)
            return;
        // it comes from above, leaving a trail
        Vector2 goal = corner + (Spot(birth, Math.Min(birth.Number, SkyFigure.Full - 1)) + new Vector2(0.5f)) * Pixel;
        for (int j = 9; j >= 0; j--)
        {
            float t = (float)Math.Clamp((age - j * 24 - 250) / (ArriveMs - 250), 0, 1);
            if (t <= 0f)
                continue;
            float fall = t * t;
            var from = new Vector2(goal.X + 210f, goal.Y - 190f);
            SkyInk.Star(b, Vector2.Lerp(from, goal, fall), j == 0 ? SkyInk.Large : SkyInk.Small, false, 1f - j / 10f, j == 0 ? 4f : 3f, now, j);
        }
    }
}
