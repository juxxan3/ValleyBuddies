using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Sky;
using Sheet = ValleyBuddies.Systems.Duo.DuoInk.Sheet;

namespace ValleyBuddies.Systems.Duo;

/// <summary>The strikes with weight: blades, a burning ball, hammers, bombs, a wave, things that ride over everything and herds.</summary>
internal static partial class DuoShow
{
    private const string Cursors = "LooseSprites\\Cursors";

    /// <summary>What each shape needs before it begins.</summary>
    private static void Prepare(Stage s)
    {
        switch (s.Art.Shape)
        {
            case DuoShape.Herd:
                foreach (string animal in s.Art.With.Split('|'))
                {
                    Texture2D sheet = Game1.content.Load<Texture2D>("Animals\\" + animal);
                    int side = sheet.Width / 4;
                    s.Things.Add(new Thing(sheet, new Rectangle(0, side, side, side)));     // the row that goes to the right
                }
                break;
            case DuoShape.Ride:
                s.Things.Add(s.Art.With switch
                {
                    "bus" => new Thing(Game1.mouseCursors, new Rectangle(288, 1247, 128, 64)),
                    "bear" => new Thing(Game1.content.Load<Texture2D>("Characters\\Bear"), new Rectangle(0, 96, 32, 32)),
                    _ => new Thing(Game1.mouseCursors, new Rectangle(405, 1854, 47, 33))
                });
                break;
            case DuoShape.Hammer:
                s.Things.AddRange(Gather(s.Art.With switch { "wood" => "(O)388 (O)709 (O)388", "pan" => "(O)194 (O)210 (O)194 (O)201", _ => "(O)390 (O)382 (O)378 (O)390" }));
                if (s.Art.With == "iron")
                    Weigh(s, Of(Sheet.Anvil, 0), 8f, 1);
                else if (s.Art.With == "wood")
                    Weigh(s, new Thing(Game1.content.Load<Texture2D>("Buildings\\Shed"), new Rectangle(0, 0, 112, 128)), 4f, 0);
                else
                    Weigh(s, Of(HammerOf(s), 0), 10f, 1, turn: MathF.PI);           // head first
                break;
            case DuoShape.Flock when s.Art.With == "books":
                s.Things.AddRange(Gather("letters"));
                Weigh(s, Of(Sheet.Tome, 0), 6f, 1, spin: 0.5f);
                break;
            default:
                s.Things.AddRange(Gather(s.Art.With));
                if (s.Art.Shape == DuoShape.Rain && s.Things.Count > 0)
                    Weigh(s, s.Things[0], 24f, 2, spin: 1.4f);
                break;
        }
        if (s.Full)
        {
            SkyFigure figure = SkyFigure.Of(s.Who.Name);
            s.Sky = new Shining { Figure = figure, Painting = SkyScene.PaintFigure(figure, Shining.Unit) };
        }
    }

    /// <summary>What falls at the end: how large it is, how many times its pixels are cut in halves, and how it turns on its way down.</summary>
    private static void Weigh(Stage s, Thing thing, float scale, int halves, float turn = 0f, float spin = 0f)
    {
        (Texture2D texture, Rectangle source, int times) = DuoInk.Enlarge(thing.Texture, thing.Source, halves);
        s.Giant = new Thing(texture, source);
        (s.GiantScale, s.GiantTurn, s.GiantSpin) = (scale / times, turn, spin);
    }

    private static Sheet HammerOf(Stage s) => s.Art.With switch { "wood" => Sheet.Mallet, "pan" => Sheet.Pan, _ => Sheet.Hammer };

    private static void CleanUp(Stage s)
    {
        s.Sky?.Painting.Dispose();
        foreach (Texture2D? photo in s.Photos)
            photo?.Dispose();
        if (s.Art.Shape != DuoShape.Void || s.Place == null)
            return;
        foreach (NPC npc in s.Place.characters)
        {
            if (npc is StardewValley.Monsters.Monster)
                npc.drawOffset = Vector2.Zero;      // the hole was pulling at them
        }
    }

    /// <summary>Whether the companion is inside of what is seen: the one who drives is not standing there too.</summary>
    private static bool IsAway(Stage s)
    {
        if (s.Art.With is not ("bus" or "motorcycle"))
            return false;
        double age = Clock - s.Start;
        return age > 110 && age < s.Three + 330;
    }

    private static void Floor(SpriteBatch b, Stage s, double age)
    {
        switch (s.Art.Shape)
        {
            case DuoShape.Hammer: case DuoShape.Ball: case DuoShape.Rain: Cracks(b, s, age); break;
            case DuoShape.Runes: RuneFloor(b, s, age); break;
            case DuoShape.Void: VoidFloor(b, s, age); break;
            case DuoShape.Bloom: BloomFloor(b, s, age); break;
            case DuoShape.Concert: Lamps(b, s, age); break;
        }
    }

    private static void Front(SpriteBatch b, Stage s, double age)
    {
        switch (s.Art.Shape)
        {
            case DuoShape.Blades: Blades(b, s, age); break;
            case DuoShape.Ball: Ball(b, s, age); break;
            case DuoShape.Hammer: Hammers(b, s, age); break;
            case DuoShape.Bombs: Bombs(b, s, age); break;
            case DuoShape.Wave: Wave(b, s, age); break;
            case DuoShape.Ride: Ride(b, s, age); break;
            case DuoShape.Herd: Herd(b, s, age); break;
            case DuoShape.Flock: Flock(b, s, age); break;
            case DuoShape.Pulse: Pulse(b, s, age); break;
            case DuoShape.Rain: Rain(b, s, age); break;
            case DuoShape.Bloom: Bloom(b, s, age); break;
            case DuoShape.Storm: Storm(b, s, age); break;
            case DuoShape.Runes: Runes(b, s, age); break;
            case DuoShape.Void: Void(b, s, age); break;
            case DuoShape.Concert: Concert(b, s, age); break;
            case DuoShape.Shout: Shout(b, s, age); break;
            case DuoShape.Photo: Photo(b, s, age); break;
            case DuoShape.Whirl: Whirl(b, s, age); break;
        }
    }

    /// <summary>Where the hands of the companion are.</summary>
    private static Vector2 Hands(Stage s) => L(s.Who.getStandingPosition()) - new Vector2(0f, 58f);

    // ------------------------------------------------------------------ blades
    /// <summary>
    /// The two of them cross the place from enemy to enemy, one from each side, leaving a cut of light in each; at the end the
    /// two cuts meet in the middle.
    /// </summary>
    private static void Blades(SpriteBatch b, Stage s, double age)
    {
        Vector2 middle = L(s.Center);
        Dash(b, s, s.Who, age, 0);
        Dash(b, s, s.Owner, age, 1);

        int spots = s.Spots.Length, cuts = Math.Min(24, 9 + spots * 3);
        for (int i = 0; i < cuts; i++)
        {
            float t = Part(age, 150 + (s.Three - 430) * i / cuts, 260);
            Vector2 at = L(s.Spots[i % spots]) + new Vector2(D(s, i, 1) - 0.5f, D(s, i, 2) - 0.5f) * 56f;
            Cut(b, s, at, t, 3f + 2f * D(s, i, 3), D(s, i, 4) * MathF.Tau, i % 2 == 0);
        }
        Cut(b, s, middle, Part(age, s.Three - 110, 380), 12f, -0.45f, false);
        Cut(b, s, middle, Part(age, s.Three - 20, 380), 12f, 0.75f, true);
        Pieces(b, s, s.Things, middle, age - s.Three, 14, 0.62f, 4f, 40);
    }

    private static void Cut(SpriteBatch b, Stage s, Vector2 at, float t, float scale, float turn, bool flip)
    {
        if (t is <= 0f or >= 1f)
            return;
        int picture = (int)(t * 6f);
        DuoInk.Draw(b, Sheet.Slash, picture, at + new Vector2(0f, scale * 1.5f), SkyCanvas.Shade(s.Art.Deep, 0.7f), scale * 1.08f, turn, flip);
        DuoInk.Draw(b, Sheet.Slash, picture, at, s.Art.Light, scale, turn, flip);
        DuoInk.Draw(b, Sheet.Slash, picture, at, Color.White, scale, turn, flip, row: 1);
        DuoInk.Soft(b, at, 70f * scale, 40f * scale, s.Art.Light, 0.3f * (1f - t), turn);
    }

    private const int Stops = 4;
    private const double DashFrom = 120;

    /// <summary>Which enemy they are with, and for how long; -1 when they are in their place.</summary>
    private static (int Stop, double Since) StopAt(Stage s, double age)
    {
        double step = (s.Three + 60 - DashFrom) / Stops;
        int stop = age < DashFrom ? -1 : (int)((age - DashFrom) / step);
        return stop < 0 || stop >= Stops ? (-1, 0) : (stop, age - DashFrom - stop * step);
    }

    /// <summary>One of the two goes from enemy to enemy and comes back. What moves is only how they are drawn.</summary>
    private static void Dash(SpriteBatch b, Stage s, Character someone, double age, int which)
    {
        const int stops = Stops;
        double from = DashFrom, step = (s.Three + 60 - from) / stops;
        Vector2 home = someone.getStandingPosition();
        Vector2 At(int stop)
        {
            if (stop < 0 || stop > stops)
                return home;
            if (stop == stops)
                return home;
            Vector2 enemy = stop == stops - 1 ? s.Center : s.Spots[(stop + which) % s.Spots.Length];
            return enemy + new Vector2((stop + which) % 2 == 0 ? -84f : 84f, stop == stops - 1 ? 26f : 18f);
        }

        int now = age < from ? -1 : Math.Min(stops, (int)((age - from) / step));
        float t = age < from ? 0f : Smooth(Part(age, from + now * step, 105));
        Vector2 before = now < 0 ? home : At(now - 1), here = now < 0 ? home : Vector2.Lerp(before, At(now), t);
        someone.drawOffset = age > s.Three + Rest ? Vector2.Zero : here - home;
        if (now < 0 || now > stops)
            return;
        // the light they leave when they move
        float left = 1f - Part(age, from + now * step, 230);
        if (left <= 0f || Vector2.DistanceSquared(before, At(now)) < 400f)
            return;
        Vector2 a = L(before) - new Vector2(0f, 46f), z = L(here) - new Vector2(0f, 46f), way = z - a;
        Color tone = which == 0 ? s.Art.Light : Color.Lerp(s.Art.Light, Color.White, 0.6f);
        DuoInk.Soft(b, (a + z) / 2f, way.Length() * 1.25f, 96f * left, tone, 0.75f * left, MathF.Atan2(way.Y, way.X));
        DuoInk.Soft(b, (a + z) / 2f, way.Length() * 1.1f, 26f * left, Color.White, 0.9f * left, MathF.Atan2(way.Y, way.X));
    }

    // ------------------------------------------------------------------ the ball
    private static readonly double[] BallTimes = new double[7];
    private static readonly Vector2[] BallStops = new Vector2[7];

    /// <summary>A gridball on fire that bounces from one to another, goes up out of sight and comes down like a star.</summary>
    private static void Ball(SpriteBatch b, Stage s, double age)
    {
        Vector2 middle = L(s.Center);
        int spots = s.Spots.Length;
        BallTimes[0] = 130;
        BallTimes[1] = (130 + s.One) / 2;
        BallTimes[2] = s.One;
        BallTimes[3] = (s.One + s.Two) / 2;
        BallTimes[4] = s.Two;
        BallTimes[5] = s.Two + 230;
        BallTimes[6] = s.Three;
        BallStops[0] = Hands(s);
        for (int i = 1; i < 5; i++)
            BallStops[i] = L(s.Spots[(i - 1) % spots]) + (spots > 1 ? Vector2.Zero : new Vector2(i % 2 == 0 ? 130f : -130f, i > 2 ? 40f : -20f));
        BallStops[5] = new Vector2(middle.X + 40f, -260f);
        BallStops[6] = middle;

        Vector2 At(double when, out float size)
        {
            size = 5f;
            if (when <= BallTimes[0])
                return BallStops[0];
            for (int i = 1; i < 7; i++)
            {
                if (when > BallTimes[i])
                    continue;
                float t = Part(when, BallTimes[i - 1], BallTimes[i] - BallTimes[i - 1]);
                if (i == 6)
                {
                    size = 5f + 9f * t;
                    t *= t;
                }
                return Vector2.Lerp(BallStops[i - 1], BallStops[i], t) - new Vector2(0f, i < 5 ? Hop(t) * 92f : 0f);
            }
            return BallStops[6];
        }

        for (int i = 1; i < 5; i++)
        {
            float t = Part(age, BallTimes[i], 260);
            if (t is <= 0f or >= 1f)
                continue;
            DuoInk.Draw(b, Sheet.Shock, (int)(t * 8f), BallStops[i], DuoInk.Glow(s.Art.Light, 0.9f), 2f);
            DuoInk.Draw(b, Sheet.Hit, (int)(t * 5f), BallStops[i], Color.White, 3f, i);
        }
        if (age < s.Three)
        {
            for (int j = 15; j >= 0; j--)
            {
                Vector2 at = At(age - j * 13, out float size);
                float left = 1f - j / 16f;
                DuoInk.Soft(b, at, size * 30f * left, size * 30f * left, j < 5 ? new Color(255, 236, 150) : j < 10 ? s.Art.Light : new Color(226, 60, 30), 0.55f * left);
            }
            Vector2 ball = At(age, out float now);
            b.Draw(Game1.mouseCursors, ball, new Rectangle(405 + (int)(age / 45) % 6 * 14, 1916, 14, 8), Color.White, (float)age * 0.012f, new Vector2(7f, 4f), now, SpriteEffects.None, 1f);
            return;
        }
        DuoInk.Boom(b, middle, Part(age, s.Three, 560), s.Art.Light, new Color(206, 52, 28), 8.5f, 0.4f);
        for (int i = 0; i < 6; i++)
            DuoInk.Boom(b, middle + new Vector2(MathF.Cos(i * 1.05f) * 210f, MathF.Sin(i * 1.05f) * 120f), Part(age, s.Three + 60 + i * 34, 380), s.Art.Light, new Color(206, 52, 28), 2.8f, i);
    }

    // ------------------------------------------------------------------ hammers
    private static void Hammers(SpriteBatch b, Stage s, double age)
    {
        Sheet sheet = HammerOf(s);
        for (int blow = 0; blow < 2; blow++)
        {
            double at = s.Beat(blow);
            if (age < at - 320 || age > at + 260)
                continue;
            // it goes back, and then down in an instant
            float back = Out(Part(age, at - 320, 210)), down = Part(age, at - 100, 100), gone = Part(age, at + 130, 130);
            float side = blow == 0 ? 1f : -1f, turn = (-0.35f - 0.55f * back + (MathF.PI / 2f + 0.9f) * down * down) * side;
            const float scale = 6f;
            Vector2 target = L(s.Spots[blow % s.Spots.Length]) + (s.Spots.Length > 1 ? Vector2.Zero : new Vector2(blow == 0 ? -80f : 80f, 0f)), grip = target + new Vector2(-side * 46f * scale, 10f);
            DuoInk.DrawFrom(b, sheet, grip + new Vector2(10f, 14f), new Vector2(22f, 60f), Color.Black * (0.35f * (1f - gone)), scale, turn);
            DuoInk.DrawFrom(b, sheet, grip, new Vector2(22f, 60f), Color.White * (Out(Part(age, at - 320, 90)) * (1f - gone)), scale, turn);
            Pieces(b, s, s.Things, target, age - at, 9, 0.46f, 3.4f, 20 + blow * 5, 520);
            float ring = Part(age, at, 340);
            if (ring is > 0f and < 1f)
                DuoInk.Draw(b, Sheet.Shock, (int)(ring * 8f), target + new Vector2(0f, 16f), DuoInk.Glow(s.Art.Light, 0.9f), 2.8f);
        }

        Drop(b, s, age, new Color(222, 206, 186));
    }

    /// <summary>Something enormous falls on all of them, stays there for a moment, and goes away in a cloud of dust.</summary>
    private static void Drop(SpriteBatch b, Stage s, double age, Color dust)
    {
        if (s.Giant.Texture == null)
            return;
        Thing thing = s.Giant;
        float scale = s.GiantScale;
        Vector2 middle = L(s.Center);
        float fall = Part(age, s.Three - 270, 270), gone = Part(age, s.Three + 380, 300);
        if (fall <= 0f || gone >= 1f)
            return;
        float wide = thing.Source.Width * scale, tall = thing.Source.Height * scale, ground = middle.Y + 72f;
        float squash = age > s.Three ? 1f - 0.22f * MathF.Sin(Part(age, s.Three, 240) * MathF.PI) : 1.1f;
        float shake = age > s.Three ? MathF.Sin((float)age * 0.09f) * 9f * (1f - Part(age, s.Three, 240)) : 0f;
        if (gone < 0.3f)
        {
            DuoInk.Soft(b, new Vector2(middle.X, ground - 6f), wide * 1.7f * fall, wide * 0.6f * fall, s.Art.Light, 0.35f * fall);
            Shadow(b, new Vector2(middle.X, ground - 8f), wide / 13f * fall, 0.85f * fall);
            var spot = new Vector2(middle.X + shake, ground - tall * squash / 2f - (1f - fall * fall) * (Game1.viewport.Height + tall * 0.4f));
            if (fall < 1f)
                DuoInk.Soft(b, spot - new Vector2(0f, tall * 0.7f), wide, 900f, s.Art.Light, 0.6f);
            Show(b, thing, spot, scale, s.GiantTurn + (1f - fall) * s.GiantSpin, 1f, SpriteEffects.None, squash);
        }
        Pieces(b, s, s.Things, middle, age - s.Three, 26, 0.85f, 4.4f, 50, 760);
        float open = Out(Part(age, s.Three, 520));
        for (int i = 0; i < 12; i++)
        {
            float way = i * MathF.Tau / 12f;
            Puff(b, new Vector2(middle.X + MathF.Cos(way) * (wide * 0.36f + 200f * open), ground - 20f + MathF.Sin(way) * (wide * 0.1f + 80f * open)), Part(age, s.Three + i % 3 * 40, 520), dust, 9f);
        }
        // where it was, a cloud
        for (int i = 0; i < 16; i++)
            Puff(b, new Vector2(middle.X + (D(s, i, 81) - 0.5f) * wide * 0.9f, ground - 20f - D(s, i, 82) * tall * 0.8f - 26f * gone), Part(age, s.Three + 340 + i % 4 * 26, 260), Color.Lerp(dust, Color.White, 0.4f), 11f);
    }

    /// <summary>What the last blow leaves on the ground.</summary>
    private static void Cracks(SpriteBatch b, Stage s, double age)
    {
        float t = Part(age, s.Three, 90), left = 1f - Part(age, s.Three + 420, 320);
        if (t <= 0f || left <= 0f)
            return;
        Vector2 middle = L(s.Center) + new Vector2(0f, 26f);
        int picture = (int)(t * 2.99f);
        DuoInk.Draw(b, Sheet.Crack, picture, middle + new Vector2(0f, 6f), SkyCanvas.Shade(s.Art.Deep, 0.4f) * left, 8f);
        DuoInk.Draw(b, Sheet.Crack, picture, middle, DuoInk.Glow(s.Art.Light, left * 0.9f), 8f);
    }

    // ------------------------------------------------------------------ bombs
    private static void Bombs(SpriteBatch b, Stage s, double age)
    {
        Vector2 hands = Hands(s), middle = L(s.Center);
        int aims = Math.Clamp(s.Spots.Length, 3, 7);
        for (int blow = 0; blow < 3; blow++)
        {
            for (int j = 0; j < aims; j++)
            {
                double lands = s.Beat(blow) + (j - aims / 2) * 26, leaves = lands - 340;
                int which = blow * 10 + j;
                Vector2 goal = blow == 2 ? middle + new Vector2(MathF.Cos(which * 2.4f) * 150f, MathF.Sin(which * 2.4f) * 84f) : L(s.Spots[j % s.Spots.Length]) + new Vector2(D(s, which, 5) - 0.5f, D(s, which, 6) - 0.5f) * (j < s.Spots.Length ? 20f : 150f);
                float t = Part(age, leaves, 340);
                if (t is > 0f and < 1f && s.Things.Count > 0)
                {
                    Vector2 at = Vector2.Lerp(hands, goal, t) - new Vector2(0f, Hop(t) * (150f + 60f * D(s, which, 7)));
                    Shadow(b, Vector2.Lerp(hands + new Vector2(0f, 50f), goal, t), 3f, 0.6f);
                    Show(b, s.Things[which % s.Things.Count], at, 4f, (float)age * 0.011f + j);
                    DuoInk.Soft(b, at + new Vector2(8f, -26f), 26f, 26f, new Color(255, 220, 120), 0.8f);
                }
                DuoInk.Boom(b, goal, Part(age, lands, 440), s.Art.Light, s.Art.Deep, blow == 2 ? 3.6f : 2.9f, which);
            }
        }
        DuoInk.Boom(b, middle - new Vector2(0f, 20f), Part(age, s.Three + 40, 620), s.Art.Light, s.Art.Deep, 9.5f, 1.3f);
    }

    // ------------------------------------------------------------------ the wave
    /// <summary>A wall of water goes through everything from the side of the companion, with whatever lives in it.</summary>
    private static void Wave(SpriteBatch b, Stage s, double age)
    {
        int wide = Game1.viewport.Width, tall = Game1.viewport.Height;
        Vector2 middle = L(s.Center);
        const float scale = 4f;
        float speed = (wide + 1000f) / 1240f, front = middle.X + (float)(age - s.Two) * speed * s.Side, leave = 1f - Part(age, s.Three + 260, 380);

        // the water behind it, with lines of foam that run after it
        float shore = s.Side > 0f ? -40f : wide + 40f, left = Math.Min(shore, front - s.Side * 60f), right = Math.Max(shore, front - s.Side * 60f);
        if (right > left)
        {
            b.Draw(Game1.staminaRect, new Rectangle((int)left, 0, (int)(right - left), tall), new Color(24, 88, 160) * (0.5f * leave));
            for (int i = 0; i < 34; i++)
            {
                float y = (i + 0.5f) / 34f * tall, length = 60f + 150f * D(s, i, 3), x = left + (D(s, i, 4) * (right - left + 400f) + (float)age * 0.5f * s.Side + 4000f) % Math.Max(1f, right - left);
                if (x + length < right)
                    b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)(y / 4f) * 4, (int)length, 4), new Color(190, 234, 248) * (0.65f * leave));
            }
        }

        // fish, or what the sea keeps, jumping in front of it
        for (int i = 0; i < 14 && s.Things.Count > 0; i++)
        {
            double jump = 160 + i * 74;
            float t = Part(age, jump, 520);
            if (t is <= 0f or >= 1f)
                continue;
            float y = tall * (0.12f + 0.8f * D(s, i, 5)), x = front + s.Side * (-110f + 190f * t);
            Show(b, s.Things[i % s.Things.Count], new Vector2(x, y - Hop(t) * 210f), 5f, (t * 3.2f - 1.6f) * s.Side, 1f, s.Side > 0f ? SpriteEffects.None : SpriteEffects.FlipHorizontally);
        }

        // the wave itself, one piece under another, sliding a little while it advances
        const float high = DuoInk.WaveTall * scale;
        float slide = (float)age * 0.1f % high, back = (DuoInk.WaveFront - DuoInk.WaveWide / 2f) * scale;
        for (float y = -slide; y < tall + high; y += high)
            DuoInk.Draw(b, Sheet.Wave, (int)(age / 90) % 4, new Vector2(front - s.Side * back, y + high / 2f), Color.White * Math.Min(1f, leave * 1.5f), scale, 0f, s.Side < 0f);

        // the two of them go over it, up and down again
        Float(b, s, s.Who, front);
        Float(b, s, s.Owner, front);

        for (int i = 0; i < 70; i++)
        {
            float t = (float)((age * 0.0019 + D(s, i, 8)) % 1.0);
            Vector2 at = new Vector2(front - s.Side * 34f, D(s, i, 9) * tall) + new Vector2(s.Side * (60f + 190f * D(s, i, 10)) * t, -Hop(t) * 110f);
            int side = i % 4 == 0 ? 12 : i % 2 == 0 ? 8 : 4;
            b.Draw(Game1.staminaRect, new Rectangle((int)(at.X / 4f) * 4, (int)(at.Y / 4f) * 4, side, side), (i % 3 == 0 ? new Color(176, 230, 246) : Color.White) * (leave * (1f - t * t)));
        }
    }

    /// <summary>When the wave gets to one of them it lifts them, and they are seen on top of the water.</summary>
    private static void Float(SpriteBatch b, Stage s, Character someone, float front)
    {
        float inside = (front - L(someone.getStandingPosition()).X) * s.Side, t = (inside + 40f) / 420f;
        someone.drawOffset = Vector2.Zero;
        if (t is <= 0f or >= 1f)
            return;
        float lift = MathF.Sin(t * MathF.PI);
        someone.drawOffset = new Vector2(s.Side * 26f * lift, -84f * lift);
        Vector2 feet = L(someone.getStandingPosition()) + someone.drawOffset;
        someone.draw(b);
        // the foam at their feet
        for (int i = -2; i <= 2; i++)
            b.Draw(LittleSheet, feet + new Vector2(i * 17f, 6f - MathF.Abs(i) * 3f), new Rectangle(((int)(front / 40f) + i + 40) % 3 * 16, 96, 16, 16), Color.White, 0f, new Vector2(8f), 3f, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ whoever drives over them
    /// <summary>The bus, the motorcycle or the bear: two passes to scare them, and a last one that fills the screen.</summary>
    private static void Ride(SpriteBatch b, Stage s, double age)
    {
        if (s.Things.Count == 0)
            return;
        Thing ride = s.Things[0];
        Vector2 middle = L(s.Center);
        float wide = Game1.viewport.Width;
        bool bus = s.Art.With == "bus", bear = s.Art.With == "bear";
        for (int pass = 0; pass < 3; pass++)
        {
            double half = pass == 2 ? 330 : 215, at = s.Beat(pass);
            float along = (float)((age - at) / half), dir = pass == 1 ? -s.Side : s.Side;
            if (along < -1.05f || age > at + half + 420)
                continue;
            float scale = bus ? pass == 2 ? 9f : 4f : bear ? pass == 2 ? 15f : 6f : pass == 2 ? 11f : 4f;
            float long_ = ride.Source.Width * scale, y = middle.Y + (pass == 0 ? -56f : pass == 1 ? 64f : 40f) - ride.Source.Height * scale * 0.34f;
            float reach = wide / 2f + long_ * 0.7f, x = middle.X + dir * along * reach;
            float ground = y + ride.Source.Height * scale / 2f, tail = x - dir * long_ * 0.42f, start = middle.X - dir * reach;

            // the light it leaves on the way: less for the bus, that is already large and clear
            float fade = (1f - Part(age, at + half * 0.4, 420)) * (bus ? 0.5f : 0.8f);
            if (!bear && fade > 0f)
            {
                float from = Math.Min(start, tail), to = Math.Max(start, tail);
                for (int line = 0; line < 3; line++)
                {
                    float high = bus ? scale * 3f : scale * 2.4f, level = ground - ride.Source.Height * scale * (0.2f + line * 0.22f);
                    Color tone = line == 0 ? s.Art.Light : line == 1 ? Color.Lerp(s.Art.Light, new Color(255, 90, 170), bus ? 0.25f : 0.7f) : Color.White;
                    b.Draw(Game1.staminaRect, new Rectangle((int)from, (int)(level - high), (int)(to - from), (int)(high * 2f)), DuoInk.Glow(tone, 0.24f * fade));
                    b.Draw(Game1.staminaRect, new Rectangle((int)from, (int)(level - high / 3f), (int)(to - from), (int)(high * 0.66f)), DuoInk.Glow(tone, 0.75f * fade));
                }
            }
            for (int i = 0; i < 12; i++)
            {
                double born = at - half + i * half / 6;
                float bornAt = middle.X + dir * (float)((born - at) / half) * reach - dir * long_ * 0.3f;
                Puff(b, new Vector2(bornAt - dir * 30f * Part(age, born, 400), ground - 18f - 34f * Part(age, born, 400)), Part(age, born, 400), new Color(214, 196, 176), scale * 1.1f);
            }
            if (along > 1.05f)
                continue;

            if (bus || !bear)
            {
                // the lamp in front of it
                var lamp = new Vector2(x + dir * long_ * 0.46f, ground - ride.Source.Height * scale * (bus ? 0.2f : 0.55f));
                DuoInk.Soft(b, lamp + new Vector2(dir * long_ * 0.55f, scale * 3f), long_ * 1.2f, scale * 26f, new Color(255, 244, 190), bus ? 0.4f : 0.6f);
                DuoInk.Soft(b, lamp, scale * 14f, scale * 14f, Color.White, 0.9f);
            }
            float bounce = MathF.Abs(MathF.Sin((float)age * 0.021f)) * scale * (bear ? 2.4f : 0.9f);
            var spot = new Vector2(x, y - bounce);
            Rectangle source = ride.Source;
            if (bear)
                source.X = (int)(age / 75) % 4 * 32;
            var body = ride with { Source = source };
            SpriteEffects flip = dir > 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            for (int ghost = 3; ghost > 0; ghost--)
                b.Draw(body.Texture, spot - new Vector2(dir * ghost * scale * 7f, 0f), body.Source, DuoInk.Glow(s.Art.Light, 0.3f - ghost * 0.07f), 0f, new Vector2(source.Width / 2f, source.Height / 2f), scale, flip, 1f);
            Show(b, body, spot, scale, bear ? 0f : dir * -0.02f, 1f, flip, tone: bus && pass < 2 ? Dusk : null);
        }
        Pieces(b, s, Gathered("(O)390 (O)388 (O)771"), middle, age - s.Three, 16, 0.7f, 4f, 70);
    }

    private static readonly Dictionary<string, List<Thing>> Kept = new();

    /// <summary>The same things as before, without looking for them in each drawing.</summary>
    private static List<Thing> Gathered(string names)
    {
        if (!Kept.TryGetValue(names, out List<Thing>? things) || things.Exists(static thing => thing.Texture.IsDisposed))
            Kept[names] = things = Gather(names);
        return things;
    }

    // ------------------------------------------------------------------ herds
    /// <summary>A stampede crosses the place, and at the end the largest one of all jumps on them.</summary>
    private static void Herd(SpriteBatch b, Stage s, double age)
    {
        const int many = 24;
        Vector2 middle = L(s.Center);
        float wide = Game1.viewport.Width, tall = Game1.viewport.Height;
        for (int i = 0; i < many; i++)
        {
            // from the farthest row to the nearest, so the ones in front cover the others
            float y = tall * 0.1f + (i + 0.5f) / many * tall * 0.86f;
            double crosses = s.One - 330 + (s.Three - s.One + 220) * D(s, i, 1);
            float speed = wide / (560f + 260f * D(s, i, 2)), x = middle.X + s.Side * (float)(age - crosses) * speed;
            Thing one = s.Things[i % s.Things.Count];
            int side = one.Source.Width;
            float scale = side <= 16 ? 5f : 4.4f;
            if (x < -160f || x > wide + 160f)
                continue;
            float hop = MathF.Abs(MathF.Sin((float)age * 0.016f + i)) * (side <= 16 ? 30f : 14f);
            Shadow(b, new Vector2(x, y + side * scale * 0.42f), side * scale / 13f, 0.7f);
            for (int dust = 1; dust < 4; dust++)
                Puff(b, new Vector2(x - s.Side * dust * 44f, y + side * scale * 0.38f - dust * 7f), 0.2f + dust * 0.2f, new Color(168, 152, 134), 4f);
            Rectangle source = one.Source;
            source.X = ((int)(age / 70) + i) % 4 * side;
            Show(b, one with { Source = source }, new Vector2(x, y - hop), scale, 0f, 1f, s.Side > 0f ? SpriteEffects.None : SpriteEffects.FlipHorizontally, tone: Dusk);
        }

        // the queen of them all
        float t = Part(age, s.Three - 420, 420), leave = Part(age, s.Three + 260, 330);
        if (t <= 0f || leave >= 1f)
            return;
        Thing queen = s.Things[0];
        int size = queen.Source.Width;
        float large = size <= 16 ? 22f : 13f, body = size * large;
        Vector2 from = new(middle.X - s.Side * (wide / 2f + body), middle.Y), to = middle - new Vector2(0f, body * 0.36f);
        Vector2 at = leave > 0f ? to + new Vector2(s.Side * leave * (wide / 2f + body), -Hop(leave * 0.8f) * 260f) : Vector2.Lerp(from, to, t) - new Vector2(0f, Hop(t) * 330f);
        float squash = age > s.Three && leave <= 0f ? 1f - 0.24f * MathF.Sin(Part(age, s.Three, 240) * MathF.PI) : 1f;
        Shadow(b, new Vector2(at.X, middle.Y + body * 0.1f), body / 11f, 0.8f);
        Rectangle frame = queen.Source;
        frame.X = (t < 1f || leave > 0f ? 1 : 0) * size;
        Show(b, queen with { Source = frame }, at + new Vector2(0f, (1f - squash) * body * 0.5f), large, 0f, 1f, s.Side > 0f ? SpriteEffects.None : SpriteEffects.FlipHorizontally, squash);
        for (int i = 0; i < 10; i++)
        {
            float way = i * MathF.Tau / 10f, open = Out(Part(age, s.Three, 460));
            Puff(b, middle + new Vector2(MathF.Cos(way) * (90f + 200f * open), 40f + MathF.Sin(way) * (30f + 70f * open)), Part(age, s.Three, 480), new Color(230, 214, 188), 8f);
        }
    }
}
