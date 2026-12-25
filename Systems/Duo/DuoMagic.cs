using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;
using Sheet = ValleyBuddies.Systems.Duo.DuoInk.Sheet;

namespace ValleyBuddies.Systems.Duo;

/// <summary>The strikes of light: flocks, a heartbeat, things that rain, flowers, storms, circles, music, a shout, photos and whirlwinds.</summary>
internal static partial class DuoShow
{
    // ------------------------------------------------------------------ flocks
    private const int Flyers = 27;

    /// <summary>They come out of the hands of the companion, go around above everybody, and dive in three waves.</summary>
    private static void Flock(SpriteBatch b, Stage s, double age)
    {
        bool books = s.Art.With == "books";
        for (int i = 0; i < Flyers; i++)
        {
            Vector2 at = FlyerAt(s, i, age), before = FlyerAt(s, i, age - 20), way = at - before;
            if (age < 60 + i * 9)
                continue;
            for (int j = 1; j < 5; j++)
                DuoInk.Soft(b, FlyerAt(s, i, age - j * 22), 46f - j * 7f, 46f - j * 7f, s.Art.Light, 0.24f - j * 0.045f);
            bool right = way.X > 0f;
            float large = 4f;
            Thing one;
            if (books)
            {
                one = Of(Sheet.Book, i % 4 * 2 + ((int)(age / 80) + i) % 2);
                large = 5f;
            }
            else
            {
                int wing = ((int)(age / 65) + i) % 4;
                one = new Thing(Game1.content.Load<Texture2D>("LooseSprites\\parrots"), new Rectangle((wing == 3 ? 3 : 2 + wing) * 24, i % 5 * 24, 24, 24));
            }
            float tilt = Math.Clamp(way.Y * 0.03f, -0.7f, 0.7f) * (right ? 1f : -1f);
            Show(b, one, at, large, tilt, 1f, right && !books ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
        }
        // feathers, or loose pages, where they hit
        for (int blow = 0; blow < 3; blow++)
        {
            double since = age - s.Beat(blow);
            if (since is < 0 or > 620)
                continue;
            for (int i = 0; i < 18; i++)
            {
                Vector2 at = L(s.Spots[i % s.Spots.Length]) + Fly(s, i, 20 + blow * 4, since, 0.36f, 0.0006f);
                Color tone = books ? new Color(252, 244, 220) : (i % 5) switch { 0 => new Color(90, 200, 96), 1 => new Color(230, 60, 70), 2 => new Color(80, 130, 240), 3 => new Color(255, 214, 70), _ => new Color(240, 140, 60) };
                b.Draw(Game1.staminaRect, at, null, tone * (1f - Part(since, 380, 240)), (float)since * 0.01f + i, new Vector2(0.5f), books ? new Vector2(12f, 16f) : new Vector2(6f, 18f), SpriteEffects.None, 1f);
            }
        }
        if (books)
            Drop(b, s, age, new Color(236, 224, 204));
        else
            Rainbow(b, s, age);
        if (s.Art.Heal > 0f)
            Crosses(b, s, age);
    }

    /// <summary>A bow of seven colors that starts behind the companion and falls on the enemies with the last blow.</summary>
    private static void Rainbow(SpriteBatch b, Stage s, double age)
    {
        const float scale = 4f, reach = (DuoInk.RainbowTall - 20f) * scale;
        float grow = Part(age, s.Three - 330, 330), leave = Part(age, s.Three + 330, 260);
        if (grow <= 0f || leave >= 1f)
            return;
        Color[] seven = DuoInk.Seven;
        Vector2 end = L(s.Center) + new Vector2(0f, 40f), bow = end - new Vector2(s.Side * reach, DuoInk.RainbowTall * scale / 2f);
        int picture = leave > 0f ? 7 + (int)(leave * 2.99f) : Math.Min(6, (int)(grow * 7f));
        DuoInk.Soft(b, bow, 1000f, 620f, Color.White, 0.22f * grow * (1f - leave));
        DuoInk.Draw(b, Sheet.Rainbow, picture, bow, Color.White, scale, 0f, s.Side < 0f);
        // where it falls, all its colors at once
        for (int i = 0; i < 42; i++)
        {
            double since = age - s.Three;
            if (since is < 0 or > 680)
                break;
            Vector2 at = end + Fly(s, i, 61, since, 0.72f);
            int side = i % 3 == 0 ? 16 : 12;
            b.Draw(Game1.staminaRect, new Rectangle((int)(at.X / 4f) * 4, (int)(at.Y / 4f) * 4, side, side), seven[i % seven.Length] * (1f - Part(since, 420, 260)));
        }
        if (age > s.Three)
            DuoInk.Soft(b, end, 560f, 300f, Color.White, 0.7f * (1f - Part(age, s.Three, 420)));
    }

    private static Vector2 FlyerAt(Stage s, int which, double age)
    {
        int blow = which % 3, place = which / 3;
        double dives = s.Beat(blow) - 190 + place * 14, hits = dives + 190;
        Vector2 middle = L(s.Center);
        Vector2 Round(double when)
        {
            float open = Out(Part(when, 60 + which * 9, 520)), turn = (float)when * 0.0062f + which * MathF.Tau / Flyers * 2f;
            var ring = middle + new Vector2(MathF.Cos(turn) * (190f + 90f * D(s, which, 2)), MathF.Sin(turn) * (80f + 40f * D(s, which, 3)) - 130f - 60f * D(s, which, 4));
            return Vector2.Lerp(Hands(s), ring, open);
        }

        if (age < dives)
            return Round(age);
        Vector2 goal = L(s.Spots[place % s.Spots.Length]);
        if (age < hits)
        {
            float t = Part(age, dives, 190);
            return Vector2.Lerp(Round(dives), goal, t * t);
        }
        // and up again, out of sight
        float up = Part(age, hits, 620), side = D(s, which, 5) * 2f - 1f;
        return goal + new Vector2(side * 420f * up, -900f * up * up - 90f * up);
    }

    // ------------------------------------------------------------------ the heartbeat
    /// <summary>The line of a monitor crosses the screen; each beat hits them, and helps the two of them.</summary>
    private static void Pulse(SpriteBatch b, Stage s, double age)
    {
        Vector2 middle = L(s.Center);
        int wide = Game1.viewport.Width;
        float level = middle.Y + 8f, pen = PenAt(s, age, wide), left = 1f - Part(age, s.Three + 330, 260);

        for (int blow = 0; blow < 3; blow++)
        {
            float t = Part(age, s.Beat(blow), 420);
            if (t is <= 0f or >= 1f)
                continue;
            DuoInk.Draw(b, Sheet.Shock, (int)(t * 8f), middle, DuoInk.Glow(s.Art.Light, 0.9f), blow == 2 ? 10f : 6f);
        }

        float last = HeartLine(s, 0, wide) + level;
        for (int x = 8; x < Math.Min(wide, pen); x += 8)
        {
            float y = level + HeartLine(s, x, wide), top = Math.Min(y, last), high = Math.Abs(y - last), strength = Math.Max(0.3f, 1f - (pen - x) / (wide * 0.75f)) * left;
            b.Draw(Game1.staminaRect, new Rectangle(x - 12, (int)top - 14, 32, (int)high + 28), DuoInk.Glow(s.Art.Light, 0.13f * strength));
            b.Draw(Game1.staminaRect, new Rectangle(x - 8, (int)top - 6, 16, (int)high + 12), DuoInk.Glow(s.Art.Light, 0.4f * strength));
            b.Draw(Game1.staminaRect, new Rectangle(x - 4, (int)top - 2, 12, (int)high + 6), Color.Lerp(s.Art.Light, Color.White, 0.75f) * strength);
            last = y;
        }
        if (pen < wide)
            DuoInk.Soft(b, new Vector2(pen, last), 90f, 90f, Color.White, 0.9f * left);

        // the heart in the middle
        float shown = Part(age, 120, 180) * (1f - Part(age, s.Three + 260, 200)), swell = 0f;
        for (int blow = 0; blow < 3; blow++)
            swell = Math.Max(swell, 1f - MathF.Abs((float)(age - s.Beat(blow) - 40)) / 130f);
        float size = 4.4f + 1.1f * (age > s.One ? 1 : 0) + 1.3f * (age > s.Two ? 1 : 0) + Math.Max(0f, swell) * 1.8f + (age > s.Three ? 3f * Part(age, s.Three, 300) : 0f);
        DuoInk.Soft(b, middle - new Vector2(0f, 96f), size * 62f, size * 62f, new Color(255, 90, 120), 0.5f * shown);
        DuoInk.Draw(b, Sheet.Heart, 0, middle - new Vector2(0f, 96f), Color.White * shown, size);
        Crosses(b, s, age);
    }

    private static float PenAt(Stage s, double age, int wide) => (float)((age - 60) / (s.Three + 170 - 60)) * wide * 0.98f;

    /// <summary>The height of the line in a column: flat, and a peak where the pen was at each blow.</summary>
    private static float HeartLine(Stage s, float x, int wide)
    {
        for (int blow = 0; blow < 3; blow++)
        {
            float d = (x - PenAt(s, s.Beat(blow), wide)) / 104f, high = blow == 2 ? 250f : 150f;
            if (d is < -1f or > 1f)
                continue;
            (float At, float Value)[] shape = Beat;
            for (int i = 1; i < shape.Length; i++)
            {
                if (d <= shape[i].At)
                    return MathHelper.Lerp(shape[i - 1].Value, shape[i].Value, (d - shape[i - 1].At) / (shape[i].At - shape[i - 1].At)) * high;
            }
        }
        return 0f;
    }

    private static readonly (float At, float Value)[] Beat = { (-1f, 0f), (-0.72f, 0f), (-0.56f, -0.14f), (-0.4f, 0f), (-0.2f, 0.14f), (0f, -1f), (0.17f, 0.52f), (0.3f, 0f), (0.52f, 0f), (0.7f, -0.2f), (0.88f, 0f), (1f, 0f) };

    /// <summary>Green crosses go up around the two of them when a strike also cures.</summary>
    private static void Crosses(SpriteBatch b, Stage s, double age)
    {
        for (int i = 0; i < 16; i++)
        {
            float t = Part(age, s.Three - 80 + i * 26, 560);
            if (t is <= 0f or >= 1f)
                continue;
            Vector2 at = L((i % 2 == 0 ? s.Owner : (Character)s.Who).getStandingPosition()) + new Vector2((D(s, i, 31) - 0.5f) * 104f, -20f - 100f * t - 40f * D(s, i, 32));
            at = new Vector2(MathF.Round(at.X / 4f) * 4f, MathF.Round(at.Y / 4f) * 4f);
            Color tone = new Color(120, 255, 150) * (1f - t * t), rim = new Color(20, 90, 60) * (1f - t * t);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 12, (int)at.Y - 4, 28, 12), rim);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 4, (int)at.Y - 12, 12, 28), rim);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 8, (int)at.Y, 20, 4), tone);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X, (int)at.Y - 8, 4, 20), tone);
        }
    }

    // ------------------------------------------------------------------ what falls from the sky
    /// <summary>The kitchen, the shop or the taxes of somebody fall on them, and at the end the largest piece of all.</summary>
    private static void Rain(SpriteBatch b, Stage s, double age)
    {
        if (s.Things.Count == 0)
            return;
        const int many = 34;
        for (int i = 0; i < many; i++)
        {
            double lands = s.One - 190 + (s.Three - 330 - s.One + 190) * i / many;
            if (age < lands - 260 || age > lands + 430)
                continue;
            Vector2 goal = i % 3 != 2 ? L(s.Spots[i % s.Spots.Length]) + new Vector2(D(s, i, 1) - 0.5f, D(s, i, 2) - 0.5f) * 80f : L(s.Center) + new Vector2((D(s, i, 1) - 0.5f) * 760f, (D(s, i, 2) - 0.5f) * 400f);
            Thing one = s.Things[i % s.Things.Count];
            float t = Part(age, lands - 260, 260);
            if (t < 1f)
            {
                Shadow(b, goal + new Vector2(0f, 22f), 1f + 4f * t, 0.8f * t);
                Vector2 at = goal - new Vector2(60f * (1f - t), 720f * (1f - t * t));
                DuoInk.Soft(b, at - new Vector2(6f, 60f), 34f, 170f, s.Art.Light, 0.35f, 0.08f);
                Show(b, one, at, 5f, i + t * 3f);
                continue;
            }
            float hit = Part(age, lands, 200);
            if (hit < 1f)
                DuoInk.Draw(b, Sheet.Hit, (int)(hit * 5f), goal, Color.White, 2.4f, i);
            float bounce = Part(age, lands, 430);
            Show(b, one, goal + new Vector2((D(s, i, 4) - 0.5f) * 170f * bounce, -Hop(bounce) * 96f), 4f, i + 3f + bounce * 5f, 1f - bounce * bounce);
        }

        // and the main course
        Drop(b, s, age, new Color(236, 224, 204));
        if (s.Art.Heal > 0f)
            Crosses(b, s, age);
    }

    // ------------------------------------------------------------------ flowers
    private static void BloomFloor(SpriteBatch b, Stage s, double age)
    {
        float open = Out(Part(age, 80, 900)) * (1f - Part(age, s.Three + 380, 280));
        Vector2 middle = L(s.Center) + new Vector2(0f, 20f);
        DuoInk.Soft(b, middle, 1000f * open, 520f * open, new Color(120, 230, 130), 0.42f * open);
        DuoInk.Soft(b, middle, 560f * open, 290f * open, s.Art.Light, 0.4f * open);
    }

    /// <summary>A garden comes out of the ground in three rings, each closer to the sky, around one flower for all of them.</summary>
    private static void Bloom(SpriteBatch b, Stage s, double age)
    {
        if (s.Things.Count == 0)
            return;
        Vector2 middle = L(s.Center) + new Vector2(0f, 24f);
        float leave = Part(age, s.Three + 400, 260);
        for (int ring = 2; ring >= 0; ring--)
        {
            int many = 8 + ring * 5;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < many; i++)
                {
                    float way = (i + ring * 0.4f) * MathF.Tau / many;
                    // the ones behind first
                    if (MathF.Sin(way) < 0f != (pass == 0))
                        continue;
                    float t = Part(age, s.Beat(ring) - 150 + i * 11, 300);
                    if (t <= 0f)
                        continue;
                    float grow = Back(t) * (1f - leave), far = 120f + ring * 108f, high = (54f + 26f * D(s, i, ring + 3)) * grow;
                    Vector2 foot = middle + new Vector2(MathF.Cos(way) * far, MathF.Sin(way) * far * 0.52f), head = foot - new Vector2(MathF.Sin((float)age * 0.004f + i) * 9f, high);
                    DuoInk.Stroke(b, foot, head, new Color(30, 92, 52), 12);
                    DuoInk.Stroke(b, foot, head, new Color(98, 196, 88), 4);
                    Show(b, s.Things[(i + ring) % s.Things.Count], head - new Vector2(0f, 14f), 4.6f * grow, MathF.Sin((float)age * 0.004f + i) * 0.2f);
                }
            }
        }

        float rise = Part(age, s.Three - 170, 300);
        if (rise > 0f)
        {
            float size = 21f * Back(rise) * (1f - leave);
            Vector2 head = middle - new Vector2(0f, 160f * Math.Min(1f, rise * 1.2f));
            DuoInk.Soft(b, head, size * 30f, size * 30f, s.Art.Light, 0.75f * (1f - leave));
            for (int ray = 0; ray < 12; ray++)
            {
                float way = ray * MathF.Tau / 12f + (float)age * 0.0011f;
                DuoInk.Soft(b, head + new Vector2(MathF.Cos(way), MathF.Sin(way)) * size * 13f, size * 17f, 34f, Color.White, 0.42f * rise * (1f - leave), way);
            }
            Show(b, s.Things[0], head, size, MathF.Sin((float)age * 0.005f) * 0.12f);
        }
        Scatter(b, s, age, PetalSource, 56);
        Crosses(b, s, age);
    }

    private static readonly Rectangle PetalSource = new(352, 1184, 16, 16), GreenSource = new(352, 1200, 16, 16), AutumnSource = new(352, 1216, 16, 16);

    /// <summary>Petals or leaves that fly away from the middle, turning.</summary>
    private static void Scatter(SpriteBatch b, Stage s, double age, Rectangle first, int many)
    {
        for (int i = 0; i < many; i++)
        {
            float t = Part(age, s.Three - 40 + i % 7 * 22, 760);
            if (t is <= 0f or >= 1f)
                continue;
            float way = D(s, i, 71) * MathF.Tau + t * 1.9f, far = Out(t) * (170f + 430f * D(s, i, 72));
            Vector2 at = L(s.Center) + new Vector2(MathF.Cos(way) * far, MathF.Sin(way) * far * 0.62f - 40f - 90f * t);
            b.Draw(Game1.mouseCursors, at, new Rectangle(first.X + ((int)(age / 60) + i) % 11 * 16, first.Y, 16, 16), Color.White * (1f - t * t), 0f, new Vector2(8f), i % 3 == 0 ? 5f : 4f, i % 2 == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 1f);
        }
    }

    // ------------------------------------------------------------------ lightning
    /// <summary>A ball of current grows over the companion, jumps from enemy to enemy, and calls the whole storm.</summary>
    private static void Storm(SpriteBatch b, Stage s, double age)
    {
        Vector2 coil = Hands(s) - new Vector2(0f, 74f);
        int seed = (int)(age / 48);
        float grow = Part(age, 40, s.Three - 80) * (1f - Part(age, s.Three + 60, 220)), beat = 0.85f + 0.15f * MathF.Sin((float)age * 0.05f);
        DuoInk.Soft(b, coil, (90f + 210f * grow) * beat, (90f + 210f * grow) * beat, s.Art.Light, 0.75f * Math.Min(1f, grow * 4f));
        DuoInk.Soft(b, coil, (34f + 70f * grow) * beat, (34f + 70f * grow) * beat, Color.White, Math.Min(1f, grow * 4f));
        for (int i = 0; i < 5; i++)
        {
            float way = SkyCanvas.Dice(i, seed, 3) * MathF.Tau;
            if (grow > 0.05f)
                DuoInk.Lightning(b, coil, coil + new Vector2(MathF.Cos(way), MathF.Sin(way)) * (50f + 80f * grow), s.Art.Light, 0.8f, seed + i * 7, 14f);
        }

        for (int blow = 0; blow < 3; blow++)
        {
            double at = s.Beat(blow) - 30;
            float t = Part(age, at, blow == 2 ? 460 : 260);
            if (t is <= 0f or >= 1f)
                continue;
            float strength = MathF.Pow(1f - t, 0.6f) * (seed % 3 == 0 ? 0.7f : 1f);
            Vector2 from = coil;
            for (int i = 0; i < s.Spots.Length; i++)
            {
                Vector2 spot = L(s.Spots[i]);
                if (blow < 2)
                    DuoInk.Lightning(b, from, spot, s.Art.Light, strength, seed + i * 31, 30f);
                else
                {
                    var above = new Vector2(spot.X + (D(s, i, 4) - 0.5f) * 260f, -30f);
                    DuoInk.Lightning(b, above, spot, s.Art.Light, strength, seed + i * 31, 44f);
                    DuoInk.Lightning(b, above + new Vector2(20f, 0f), spot, s.Art.Light, strength * 0.7f, seed + i * 31 + 400, 60f);
                    DuoInk.Soft(b, spot, 60f, 420f, s.Art.Light, strength * 0.4f);
                }
                DuoInk.Soft(b, spot, 180f, 130f, s.Art.Light, strength * 0.7f);
                from = spot;
            }
            if (blow < 2)
                continue;
            for (int i = 0; i < 5; i++)
            {
                float x = Game1.viewport.Width * (i + 0.5f) / 5f + (D(s, i, 9) - 0.5f) * 160f;
                DuoInk.Lightning(b, new Vector2(x, -30f), new Vector2(x + (D(s, i, 10) - 0.5f) * 200f, Game1.viewport.Height * (0.4f + 0.6f * D(s, i, 11))), s.Art.Light, strength * 0.75f, seed + i * 53, 52f);
            }
        }
        // what stays on them between one and the next
        for (int i = 0; i < s.Spots.Length && age > s.One && age < s.Three + 380; i++)
        {
            Vector2 spot = L(s.Spots[i]), side = new((SkyCanvas.Dice(i, seed, 41) - 0.5f) * 90f, (SkyCanvas.Dice(i, seed, 43) - 0.5f) * 90f);
            DuoInk.Lightning(b, spot - side, spot + side, s.Art.Light, 0.55f, seed + i, 12f);
        }
    }

    // ------------------------------------------------------------------ the circle
    private static void RuneFloor(SpriteBatch b, Stage s, double age)
    {
        float open = Back(Part(age, 90, 420)) * (1f - Part(age, s.Three + 330, 260)), strength = Math.Min(1f, open);
        if (open <= 0f)
            return;
        Vector2 middle = L(s.Center) + new Vector2(0f, 26f);
        int picture = (int)(age / 55) % DuoInk.Pictures(Sheet.Runes);
        DuoInk.Soft(b, middle, 860f * open, 440f * open, s.Art.Light, 0.35f * strength);
        DuoInk.Draw(b, Sheet.Runes, picture, middle, DuoInk.Glow(s.Art.Light, 0.95f * strength), 5.6f * open);
        DuoInk.Draw(b, Sheet.Runes, 11 - picture, middle, DuoInk.Glow(Color.Lerp(s.Art.Light, Color.White, 0.5f), 0.7f * strength), 2.7f * open);
    }

    /// <summary>Columns of light come out of the circle, each blow higher, until one reaches the sky.</summary>
    private static void Runes(SpriteBatch b, Stage s, double age)
    {
        for (int blow = 0; blow < 2; blow++)
        {
            for (int i = 0; i < s.Spots.Length; i++)
                Column(b, s, L(s.Spots[i]) + new Vector2(0f, 26f), Part(age, s.Beat(blow) - 60 + i * 24, 380), 74f, 260f + blow * 150f);
        }
        Vector2 middle = L(s.Center) + new Vector2(0f, 26f);
        Column(b, s, middle, Part(age, s.Three - 60, 560), 330f, Game1.viewport.Height + 300f);
        // sparks and signs that go up all the time
        for (int i = 0; i < 46; i++)
        {
            float t = (float)((age * (0.0008 + 0.0007 * D(s, i, 3)) + D(s, i, 4)) % 1.0), way = D(s, i, 5) * MathF.Tau, far = 60f + 320f * D(s, i, 6);
            float strength = Part(age, 160, 200) * (1f - Part(age, s.Three + 330, 200)) * MathF.Sin(t * MathF.PI);
            Vector2 at = middle + new Vector2(MathF.Cos(way) * far, MathF.Sin(way) * far * 0.5f - 210f * t);
            if (i % 4 == 0)
                SkyInk.Star(b, at, SkyInk.Medium, true, strength, 4f, age, i);
            else
                b.Draw(Game1.staminaRect, new Rectangle((int)(at.X / 4f) * 4, (int)(at.Y / 4f) * 4, 4, i % 3 == 0 ? 12 : 8), Color.Lerp(s.Art.Light, Color.White, 0.4f) * strength);
        }
    }

    /// <summary>A pillar of light that stands on a point.</summary>
    private static void Column(SpriteBatch b, Stage s, Vector2 foot, float t, float wide, float tall)
    {
        if (t is <= 0f or >= 1f)
            return;
        float up = Out(Math.Min(1f, t * 3f)), strength = 1f - t * t, thin = 1f - 0.65f * t;
        for (int layer = 0; layer < 3; layer++)
        {
            float w = wide * thin * (layer == 0 ? 1f : layer == 1 ? 0.66f : 0.3f), h = tall * up;
            Color tone = layer == 2 ? Color.White : s.Art.Light;
            b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X - w / 2f), (int)(foot.Y - h), (int)w, (int)h), DuoInk.Glow(tone, strength * (layer == 2 ? 0.8f : 0.34f)));
            // softer towards the top
            for (int step = 1; step < 6; step++)
                b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X - w / 2f), (int)(foot.Y - h - step * 18f), (int)w, 18), DuoInk.Glow(tone, strength * (layer == 2 ? 0.8f : 0.34f) * (1f - step / 6f)));
        }
        DuoInk.Soft(b, foot, wide * 2.3f, wide * 1.1f, s.Art.Light, strength * 0.9f);
    }

    // ------------------------------------------------------------------ the hole
    private static float HoleSize(Stage s, double age)
    {
        float open = Back(Part(age, 90, 420)), feed = 0.12f * (age > s.One ? 1 : 0) + 0.16f * (age > s.Two ? 1 : 0);
        // just before the end it swallows itself
        return (open + feed) * (1f - Smooth(Part(age, s.Three - 150, 150)));
    }

    private static void VoidFloor(SpriteBatch b, Stage s, double age)
    {
        float size = HoleSize(s, age);
        if (size <= 0.02f)
            return;
        Vector2 middle = L(s.Center) + new Vector2(0f, 26f);
        DuoInk.Soft(b, middle, 860f * size, 480f * size, s.Art.Light, 0.4f);
        DuoInk.Draw(b, Sheet.Void, (int)(age / 60) % 8, middle, Color.White, 6.4f * size);
    }

    /// <summary>Everything around falls into the hole, eyes look out of it, and it closes with a burst.</summary>
    private static void Void(SpriteBatch b, Stage s, double age)
    {
        Vector2 middle = L(s.Center) + new Vector2(0f, 26f);
        float size = HoleSize(s, age);
        for (int i = 0; i < 90 && age < s.Three; i++)
        {
            float t = (float)((age * (0.0011 + 0.0008 * D(s, i, 3)) + D(s, i, 4)) % 1.0), far = (1f - t * t) * (330f + 330f * D(s, i, 5)), way = D(s, i, 6) * MathF.Tau + t * 5.2f;
            Vector2 at = middle + new Vector2(MathF.Cos(way) * far, MathF.Sin(way) * far * 0.56f - (1f - t) * 60f);
            float strength = Part(age, 100, 260) * MathF.Min(1f, t * 4f);
            int side = i % 4 == 0 ? 12 : i % 2 == 0 ? 8 : 4;
            b.Draw(Game1.staminaRect, new Rectangle((int)(at.X / 4f) * 4, (int)(at.Y / 4f) * 4, side, side), (i % 3 == 0 ? new Color(20, 10, 34) : i % 3 == 1 ? s.Art.Light : new Color(236, 206, 255)) * strength);
        }
        // the enemies are pulled to it
        foreach (NPC npc in s.Place.characters)
        {
            if (npc is not StardewValley.Monsters.Monster)
                continue;
            Vector2 way = s.Center - npc.getStandingPosition();
            float pull = Smooth(Part(age, 200, s.Three - 380)) * (1f - Part(age, s.Three, 240));
            npc.drawOffset = way.Length() < 760f ? way * (0.62f * pull) + new Vector2(MathF.Sin((float)age * 0.05f + way.X) * 4f * pull, 0f) : Vector2.Zero;
        }
        // shadow hands
        for (int i = 0; i < 9 && size > 0.1f; i++)
        {
            float way = i * MathF.Tau / 9f + 0.3f, up = MathF.Max(0f, MathF.Sin((float)age * 0.006f + i * 2.1f)) * size;
            Vector2 foot = middle + new Vector2(MathF.Cos(way) * 190f * size, MathF.Sin(way) * 92f * size);
            for (int k = 0; k < 12; k++)
            {
                float h = k / 11f;
                Vector2 at = foot + new Vector2(MathF.Sin(h * 3f + (float)age * 0.008f + i) * 22f * h, -150f * h * up);
                int w = (int)((1f - h * 0.6f) * 26f);
                b.Draw(Game1.staminaRect, new Rectangle((int)(at.X / 4f) * 4 - w / 2, (int)(at.Y / 4f) * 4, w, 20), new Color(24, 12, 40) * (0.9f * Math.Min(1f, up * 2f)));
            }
            Vector2 palm = foot + new Vector2(MathF.Sin(3f + (float)age * 0.008f + i) * 22f, -150f * up - 8f);
            for (int finger = -1; finger <= 1; finger++)
                DuoInk.Stroke(b, palm, palm + new Vector2(finger * 16f, -22f), new Color(24, 12, 40) * (0.9f * Math.Min(1f, up * 2f)), 8);
        }
        // two white eyes, like his own
        float look = Part(age, s.One, 160) * (1f - Part(age, s.Three - 170, 100));
        for (int eye = -1; eye <= 1; eye += 2)
        {
            bool blink = age % 620 < 70;
            b.Draw(Game1.staminaRect, new Rectangle((int)middle.X + eye * 52 - 12, (int)middle.Y - (blink ? 2 : 18), 24, blink ? 4 : 36), Color.White * look);
        }
        // it closes, and lets everything out at once
        for (int i = 0; i < 54; i++)
        {
            float t = Part(age, s.Three, 520), way = i * MathF.Tau / 54f, far = Out(t) * (260f + 420f * D(s, i, 8));
            if (t is <= 0f or >= 1f)
                break;
            Vector2 at = middle + new Vector2(MathF.Cos(way) * far, MathF.Sin(way) * far * 0.7f);
            b.Draw(Game1.staminaRect, at, null, (i % 2 == 0 ? s.Art.Light : new Color(30, 14, 50)) * (1f - t), way, new Vector2(0.5f), new Vector2(40f + 60f * (1f - t), i % 2 == 0 ? 6f : 14f), SpriteEffects.None, 1f);
        }
        DuoInk.Boom(b, middle - new Vector2(0f, 30f), Part(age, s.Three, 460), s.Art.Light, new Color(34, 14, 60), 7f, 0.7f);
    }

    // ------------------------------------------------------------------ the concert
    private static readonly Color[] Party = { new(255, 90, 130), new(255, 214, 84), new(96, 200, 255), new(140, 236, 120), new(200, 130, 255) };

    /// <summary>A color that goes slowly from one of the party to the next: nothing large may blink.</summary>
    private static Color Hue(double age, double each, int first)
    {
        float at = (float)(age / each);
        int step = (int)at;
        return Color.Lerp(Party[(first + step) % Party.Length], Party[(first + step + 1) % Party.Length], Smooth(at - step));
    }

    /// <summary>The lamps of a stage, that swing from the ceiling.</summary>
    private static void Lamps(SpriteBatch b, Stage s, double age)
    {
        float shown = Part(age, 40, 160) * (1f - Part(age, s.Three + 420, 200));
        float tall = Game1.viewport.Height;
        for (int i = 0; i < 5; i++)
        {
            float x = Game1.viewport.Width * (i + 0.5f) / 5f, swing = MathF.Sin((float)age * 0.0036f + i * 1.4f) * 0.42f;
            var top = new Vector2(x, -20f);
            Vector2 way = new(MathF.Sin(swing), MathF.Cos(swing));
            Color tone = Hue(age, 640, i);
            for (int layer = 0; layer < 3; layer++)
                DuoInk.Soft(b, top + way * tall * 0.52f, 260f - layer * 80f, tall * 1.5f, tone, 0.24f * shown, -swing);
            DuoInk.Soft(b, top + way * tall * 0.94f, 300f, 110f, tone, 0.45f * shown);
        }
    }

    /// <summary>Each chord is a ring of sound that comes out of the guitar, with its notes in front.</summary>
    private static void Concert(SpriteBatch b, Stage s, double age)
    {
        Vector2 hands = Hands(s) + new Vector2(0f, 16f), middle = L(s.Center);
        int wide = Game1.viewport.Width, tall = Game1.viewport.Height;
        float shown = Part(age, 60, 160) * (1f - Part(age, s.Three + 420, 200));

        // the bars at the bottom follow the music
        const int bars = 44;
        float tune = (float)(age / 210);
        int step = (int)tune;
        for (int i = 0; i < bars; i++)
        {
            float beat = 0f;
            for (int blow = 0; blow < 3; blow++)
                beat = Math.Max(beat, 1f - Math.Abs((float)(age - s.Beat(blow) - 60)) / 240f);
            float level = MathHelper.Lerp(SkyCanvas.Dice(i, step, 5), SkyCanvas.Dice(i, step + 1, 5), Smooth(tune - step));
            float high = (0.2f + 0.8f * level) * (60f + 150f * Math.Max(0f, beat)) * shown;
            int w = wide / bars, blocks = (int)(high / 16f);
            for (int k = 0; k < blocks; k++)
                b.Draw(Game1.staminaRect, new Rectangle(i * w + 4, tall - (k + 1) * 16, w - 8, 12), Color.Lerp(Party[i % Party.Length], Color.White, k / 14f) * (0.85f * shown));
        }

        for (int i = 0; i < 9; i++)
        {
            float t = Part(age, 120 + i * 135, 620);
            if (t is <= 0f or >= 1f || 120 + i * 135 > s.Three)
                continue;
            Vector2 at = Vector2.Lerp(hands, middle, Smooth(t));
            DuoInk.Draw(b, Sheet.Shock, Math.Min(6, (int)(t * 7f)), at, DuoInk.Glow(Party[i % Party.Length], 1f - t), 2.2f + 3.4f * t);
        }
        for (int i = 0; i < 30; i++)
        {
            float t = Part(age, 110 + i * 38, 520);
            if (t is <= 0f or >= 1f)
                continue;
            Vector2 goal = L(s.Spots[i % s.Spots.Length]), at = Vector2.Lerp(hands, goal, t), way = Vector2.Normalize(goal - hands + new Vector2(0.01f, 0f));
            at += new Vector2(-way.Y, way.X) * MathF.Sin(t * 9f + i * 2f) * 46f;
            Note(b, at, i, Party[i % Party.Length], 4f, MathF.Sin(t * 9f) * 0.3f, 1f);
        }
        // the last chord fills everything
        float last = Part(age, s.Three - 30, 640);
        if (last is <= 0f or >= 1f)
            return;
        for (int i = 0; i < 3; i++)
        {
            float t = Part(age, s.Three - 30 + i * 110, 420);
            if (t is > 0f and < 1f)
                DuoInk.Draw(b, Sheet.Shock, (int)(t * 8f), middle, DuoInk.Glow(Party[i], 0.55f), 9f + i * 1.5f);
        }
        float size = 26f * Back(Math.Min(1f, last * 2.6f));
        Note(b, middle - new Vector2(0f, 60f) + new Vector2(0f, 8f), 1, new Color(40, 14, 40), size * 1.08f, 0.1f, 0.8f * (1f - last * last));
        Note(b, middle - new Vector2(0f, 60f), 1, Hue(age, 260, 0), size, 0.1f, 1f - last * last);
        for (int i = 0; i < 26; i++)
            Note(b, middle + Fly(s, i, 44, age - s.Three, 0.8f), i, Party[i % Party.Length], 4.4f, i + (float)age * 0.004f, 1f - last);
    }

    private static void Note(SpriteBatch b, Vector2 at, int which, Color tone, float scale, float turn, float strength) =>
        b.Draw(LittleSheet, at, new Rectangle(which % 4 * 16, 32, 16, 16), tone * strength, turn, new Vector2(8f), scale, SpriteEffects.None, 1f);

    // ------------------------------------------------------------------ the shout
    /// <summary>What somebody has been wanting to shout for years, in letters as large as the screen.</summary>
    private static void Shout(SpriteBatch b, Stage s, double age)
    {
        Vector2 mouth = Hands(s) - new Vector2(0f, 14f), middle = L(s.Center);
        for (int i = 0; i < 12; i++)
        {
            double born = 90 + i * 104;
            float t = Part(age, born, 520);
            if (t is <= 0f or >= 1f || born > s.Three + 100)
                continue;
            DuoInk.Draw(b, Sheet.Shock, Math.Min(7, (int)(t * 8f)), Vector2.Lerp(mouth, middle, t), DuoInk.Glow(i % 2 == 0 ? s.Art.Light : Color.White, 0.8f * (1f - t * 0.6f)), 2f + 7f * t);
        }
        string[] words = I18n.Get("duo.shout").Split('|');
        int wide = Game1.viewport.Width;
        for (int blow = 0; blow < 3 && blow < words.Length; blow++)
        {
            double at = s.Beat(blow) - 70, until = blow == 2 ? s.Three + 520 : s.Beat(blow + 1) - 90;
            if (age < at || age > until + 90)
                continue;
            float t = Part(age, at, 130), leave = Part(age, until, 90), larger = blow == 2 ? 3.4f : 2.6f;
            while (larger > 1f && DuoInk.Letters(null, words[blow], 0, 0, larger, Color.White, Color.Black) > wide - 90)
                larger -= 0.2f;
            float size = larger * (0.4f + 0.6f * Back(t)), shake = (1f - Part(age, at + 80, 260)) * 9f;
            int across = DuoInk.Letters(null, words[blow], 0, 0, size, Color.White, Color.Black), high = DuoInk.LettersHeight("A", size);
            var corner = new Vector2(wide / 2f - across / 2f + MathF.Sin((float)age * 0.11f) * shake, middle.Y - high / 2f - 30f + MathF.Cos((float)age * 0.13f) * shake);
            DuoInk.Letters(b, words[blow], (int)corner.X, (int)corner.Y, size, Color.Lerp(Color.White, s.Art.Light, blow == 2 ? 0.5f : 0.2f) * (1f - leave), new Color(70, 16, 20) * (1f - leave));
        }
        Scatter(b, s, age, GreenSource, 40);
    }

    // ------------------------------------------------------------------ the photos
    /// <summary>The finder of a camera looks for them; each shot is a flash, and the picture it took falls to the ground.</summary>
    private static void Photo(SpriteBatch b, Stage s, double age)
    {
        const int across = 60, down = 44, groupAcross = 156, groupDown = 100;
        int wide = Game1.viewport.Width, tall = Game1.viewport.Height;
        // two portraits, and at the end everybody together, the two of them too
        Vector2 middle = L(s.Center), first = L(s.Spots[0]), second = L(s.Spots[^1]), group = L((s.Center + s.Who.getStandingPosition() + s.Owner.getStandingPosition()) / 3f) - new Vector2(0f, 34f);
        if (s.Spots.Length == 1)
            (first, second) = (first + new Vector2(-150f, -70f), second + new Vector2(150f, 60f));

        for (int blow = 0; blow < 3; blow++)
        {
            double at = s.Beat(blow);
            if (age >= at - 34 && age < at + 60 && s.Photos[blow] == null)
                s.Photos[blow] = blow == 2 ? TakePhoto(b, group, groupAcross, groupDown) : TakePhoto(b, blow == 0 ? first : second, across, down);
        }

        if (age < s.Three + 40)
        {
            // it goes from one to the other with a small jump
            Vector2 look = age < s.One + 90 ? Vector2.Lerp(middle, first, Smooth(Part(age, 100, 230)))
                : age < s.Two + 90 ? Vector2.Lerp(first, second, Smooth(Part(age, s.One + 90, 200)))
                : Vector2.Lerp(second, group, Smooth(Part(age, s.Two + 90, 210)));
            float open = Smooth(Part(age, s.Two + 90, 210)), w = MathHelper.Lerp(across * 2f, groupAcross * 2f, open), h = MathHelper.Lerp(down * 2f, groupDown * 2f, open), shown = Part(age, 60, 120);
            Finder(b, look, w, h, Color.White * shown, age);
        }

        for (int blow = 0; blow < 3; blow++)
        {
            double at = s.Beat(blow);
            // the shutter only shuts what the finder looks at, and so does the light of the portraits; the one of everybody lights the whole screen
            Vector2 aim = blow == 0 ? first : blow == 1 ? second : group;
            var size = blow == 2 ? new Point(groupAcross * 4, groupDown * 4) : new Point(across * 4, down * 4);
            var eye = new Rectangle((int)aim.X - size.X / 2, (int)aim.Y - size.Y / 2, size.X, size.Y);
            float shut = 1f - Math.Abs((float)(age - at) - 10f) / 46f;
            if (shut > 0f)
            {
                int half = (int)(eye.Height * 0.5f * Math.Min(1f, shut * 1.5f));
                b.Draw(Game1.staminaRect, new Rectangle(eye.X, eye.Y, eye.Width, half), Color.Black * 0.9f);
                b.Draw(Game1.staminaRect, new Rectangle(eye.X, eye.Bottom - half, eye.Width, half), Color.Black * 0.9f);
            }
            float flash = 1f - Part(age, at + 40, 210);
            if (age > at + 40 && flash > 0f && Game1.options.screenFlash)
            {
                if (blow == 2)
                    b.Draw(Game1.staminaRect, new Rectangle(0, 0, wide, tall), Color.White * (flash * flash * DuoInk.LastBreath));
                else
                    DuoInk.Soft(b, aim, 560f, 400f, Color.White, flash * flash);
            }

            if (s.Photos[blow] is not { IsDisposed: false } photo || age < at + 70)
                continue;
            float t = Part(age, at + 70, blow == 2 ? 480 : 620), leave = Part(age, s.Three + 520, 220);
            float zoom = blow == 2 ? 4.3f - 0.8f * Out(t) : 5.4f - 1.2f * Out(t), turn = (blow == 0 ? -0.22f : blow == 1 ? 0.2f : -0.05f) * Out(t);
            Vector2 spot = blow == 2 ? new Vector2(wide * 0.5f, tall * 0.47f) : (blow == 0 ? new Vector2(wide * 0.17f, tall * 0.7f) : new Vector2(wide * 0.83f, tall * 0.28f));
            Vector2 now = Vector2.Lerp(aim, spot, Out(t)) + new Vector2(0f, leave * leave * tall);
            Paper(b, photo, now, zoom, turn);
        }
    }

    private static Texture2D? TakePhoto(SpriteBatch b, Vector2 look, int across, int down) =>
        DuoFace.OfWorld(b, (int)(look.X / 4f) * 4 - across * 2, (int)(look.Y / 4f) * 4 - down * 2, across, down);

    /// <summary>A print with its white edge, wider below.</summary>
    private static void Paper(SpriteBatch b, Texture2D photo, Vector2 at, float zoom, float turn)
    {
        var middle = new Vector2(0.5f);
        Vector2 size = new(photo.Width * zoom, photo.Height * zoom), low = Vector2.Transform(new Vector2(0f, 5f * zoom), Matrix.CreateRotationZ(turn));
        b.Draw(Game1.staminaRect, at + low + new Vector2(10f, 14f), null, Color.Black * 0.4f, turn, middle, size + new Vector2(8f, 18f) * zoom, SpriteEffects.None, 1f);
        b.Draw(Game1.staminaRect, at + low, null, new Color(250, 246, 236), turn, middle, size + new Vector2(8f, 18f) * zoom, SpriteEffects.None, 1f);
        b.Draw(photo, at, null, Color.White, turn, new Vector2(photo.Width / 2f, photo.Height / 2f), zoom, SpriteEffects.None, 1f);
        // a heart by hand
        Vector2 heart = at + Vector2.Transform(new Vector2(0f, (photo.Height / 2f + 7f) * zoom), Matrix.CreateRotationZ(turn));
        DuoInk.Draw(b, Sheet.Heart, 0, heart, Color.White, zoom * 0.3f, turn);
    }

    private static void Finder(SpriteBatch b, Vector2 at, float w, float h, Color tone, double age)
    {
        for (int corner = 0; corner < 4; corner++)
        {
            int sx = corner % 2 == 0 ? -1 : 1, sy = corner < 2 ? -1 : 1;
            var spot = new Vector2(at.X + sx * w, at.Y + sy * h);
            b.Draw(Game1.staminaRect, new Rectangle((int)Math.Min(spot.X, spot.X - sx * 48f), (int)spot.Y - 4, 48, 8), tone);
            b.Draw(Game1.staminaRect, new Rectangle((int)spot.X - 4, (int)Math.Min(spot.Y, spot.Y - sy * 40f), 8, 40), tone);
        }
        b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 14, (int)at.Y - 2, 28, 4), tone * 0.8f);
        b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 2, (int)at.Y - 14, 4, 28), tone * 0.8f);
        if (age % 300 < 190)
            b.Draw(Game1.staminaRect, new Rectangle((int)(at.X + w) - 40, (int)(at.Y - h) + 18, 16, 16), new Color(255, 60, 60) * (tone.A / 255f));
    }

    // ------------------------------------------------------------------ whirlwinds
    /// <summary>Leaves, petals or sand go around higher and higher, take everybody with them, and break.</summary>
    private static void Whirl(SpriteBatch b, Stage s, double age)
    {
        Vector2 from = L(s.Who.getStandingPosition()), middle = L(s.Center) + new Vector2(0f, 40f);
        float arrive = Smooth(Part(age, 120, s.One - 220)), grow = Out(Part(age, 80, s.One)) * (1f + 0.2f * Part(age, s.Two - 80, 200) + 0.35f * Part(age, s.Three - 200, 200)), burst = Part(age, s.Three, 560);
        Vector2 foot = Vector2.Lerp(from, middle, arrive) + new Vector2(MathF.Sin((float)age * 0.005f) * 26f, 0f);
        bool sand = s.Art.With == "sand", petals = s.Art.With == "petals";
        const float tall = 390f;

        for (int pass = 0; pass < 2; pass++)
        {
            // rings of wind, wider as they go up
            for (int ring = 0; ring < 9 && burst < 1f; ring++)
            {
                float h = (ring + 0.5f) / 9f, wide = (70f + 190f * h) * grow, turn = (float)age * (0.016f - 0.004f * h) + ring;
                float x = foot.X + MathF.Sin((float)age * 0.006f + h * 3f) * 24f * h, y = foot.Y - h * tall * grow;
                Color tone = Color.Lerp(s.Art.Light, Color.White, 0.4f);
                for (int k = 0; k < 16; k++)
                {
                    float way = turn + k * 0.16f;
                    if (MathF.Sin(way) < 0f != (pass == 0))
                        continue;
                    b.Draw(Game1.staminaRect, new Rectangle((int)((x + MathF.Cos(way) * wide * (1f + burst)) / 4f) * 4, (int)((y + MathF.Sin(way) * wide * 0.3f) / 4f) * 4, 20, 8), tone * ((pass == 0 ? 0.35f : 0.7f) * (k / 16f) * (1f - burst)));
                }
            }
            for (int i = 0; i < 130; i++)
            {
                float h = (D(s, i, 1) + (float)age * 0.0005f) % 1f, wide = (54f + 220f * h) * grow * (0.75f + 0.4f * D(s, i, 2)) * (1f + 2.6f * Out(burst)), way = D(s, i, 3) * MathF.Tau + (float)age * (0.0125f - 0.0045f * h);
                bool behind = MathF.Sin(way) < 0f;
                if (behind != (pass == 0))
                    continue;
                Vector2 at = foot + new Vector2(MathF.Cos(way) * wide + MathF.Sin((float)age * 0.006f + h * 3f) * 24f * h, MathF.Sin(way) * wide * 0.32f - h * tall * grow - burst * 60f);
                float strength = Part(age, 60 + i * 2, 160) * (1f - burst * burst) * (behind ? 0.75f : 1f);
                if (sand && i % 5 != 0)
                {
                    int side = i % 3 == 0 ? 12 : 8;
                    b.Draw(Game1.staminaRect, new Rectangle((int)(at.X / 4f) * 4, (int)(at.Y / 4f) * 4, side, 4 + i % 2 * 4), (i % 2 == 0 ? new Color(244, 214, 138) : new Color(214, 168, 96)) * strength);
                    continue;
                }
                if (sand)
                {
                    Puff(b, at, 0.15f + 0.6f * D(s, i, 5), new Color(250, 222, 150) * strength, 5f);
                    continue;
                }
                Rectangle first = petals ? PetalSource : i % 5 < 2 ? GreenSource : AutumnSource;
                b.Draw(Game1.mouseCursors, at, new Rectangle(first.X + ((int)(age / 55) + i) % 11 * 16, first.Y, 16, 16), Color.White * strength, 0f, new Vector2(8f), i % 4 == 0 ? 5f : 4f, i % 2 == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 1f);
            }
        }
        // the wind cuts too
        for (int i = 0; i < 12; i++)
        {
            float t = Part(age, s.One - 160 + i * 74, 240);
            Cut(b, s, L(s.Spots[i % s.Spots.Length]) + new Vector2(D(s, i, 7) - 0.5f, D(s, i, 8) - 0.5f) * 70f, t, 2.6f + D(s, i, 9), D(s, i, 6) * MathF.Tau, i % 2 == 0);
        }
    }
}
