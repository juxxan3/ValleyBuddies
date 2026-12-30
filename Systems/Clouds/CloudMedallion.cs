using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// Somebody leaning out of a cloud: a round window to the sky of the moment, a wreath of puffs around it, the portrait in
/// front of the wreath (the hair pops out of it) and a bank of cloud at the bottom, where the name goes.
/// </summary>
internal static class CloudMedallion
{
    /// <summary>Size of the whole thing, in painted pixels.</summary>
    internal const int Width = 124, Height = 116;

    /// <summary>The middle of the window: this is the point it is placed by.</summary>
    internal const int CenterX = 62, CenterY = 52;

    /// <summary>From that middle to the outside of the wreath.</summary>
    internal const int Reach = 49;

    /// <summary>The bank of cloud where the name goes, measured from the middle of the window.</summary>
    internal static readonly Rectangle Bank = new(-44, 29, 88, 22);

    private const int Frames = 8;
    private const int Columns = 4;

    private sealed class Art
    {
        public Texture2D Sheet = null!;
        public CloudBrush Brush = null!;
        public readonly bool[] Done = new bool[Frames * 2];
    }

    private static readonly Dictionary<CloudMood, Art> Painted = new();

    internal static void Forget()
    {
        foreach (Art art in Painted.Values)
            art.Sheet.Dispose();
        Painted.Clear();
        foreach (Texture2D ring in Rings.Values)
            ring.Dispose();
        Rings.Clear();
    }

    /// <summary>The square of a portrait sheet with this face, or the neutral one when the sheet does not have it.</summary>
    internal static Rectangle FaceOf(Texture2D portrait, int face)
    {
        int columns = Math.Max(1, portrait.Width / 64);
        var source = new Rectangle(face % columns * 64, face / columns * 64, 64, 64);
        return face < 0 || source.Bottom > portrait.Height ? new Rectangle(0, 0, 64, 64) : source;
    }

    /// <summary>
    /// Draws it. <paramref name="open"/> goes from 0 to 1 while it appears: the wreath swells first and then the person comes
    /// up from behind the bank.
    /// </summary>
    internal static void Draw(SpriteBatch b, NPC who, int face, SkyKind sky, CloudMood clouds, Vector2 center, float scale, float open, float strength, double now, float hop = 0f, float gauge = -1f)
        => Draw(b, who.Portrait, who.Sprite?.Texture, face, sky, clouds, center, scale, open, strength, now, hop, gauge, Whole(who));

    /// <summary>Who has no portrait is seen whole: somebody small standing, or a baby lying down.</summary>
    private static Rectangle Whole(NPC who) => who.Sprite is { SpriteHeight: < 32 } baby ? baby.SourceRect : new Rectangle(0, 0, 16, 32);

    /// <summary>The same with their pictures alone, for where there are no neighbors yet.</summary>
    internal static void Draw(SpriteBatch b, Texture2D? portrait, Texture2D? figure, int face, SkyKind sky, CloudMood clouds, Vector2 center, float scale, float open, float strength, double now, float hop = 0f, float gauge = -1f, Rectangle? piece = null)
    {
        if (open <= 0f || strength <= 0f)
            return;

        float size = scale * Swell(open);
        float rise = Math.Clamp((open - 0.35f) / 0.65f, 0f, 1f);
        rise = 1f - (1f - rise) * (1f - rise);
        Color white = Color.White * strength;
        Vector2 corner = Snap(center - new Vector2(CenterX, CenterY) * size);
        int frame = (int)(now / 210) % Frames;
        Art art = ArtOf(clouds);

        b.Draw(SkyDisc.Of(sky), Snap(center - new Vector2(SkyDisc.Size / 2f) * size), SkyDisc.Frame(now), white, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        b.Draw(art.Sheet, corner, Frame(art, frame, front: false), white, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        if (gauge >= 0f)
            Gauge(b, center, 36.5f * size, gauge, strength, now);

        if (rise > 0f)
        {
            float breath = MathF.Sin((float)now * 0.0021f) * 0.5f;
            float down = (1f - rise) * 34f + breath + 0.5f - hop;
            // what is still behind the bank is not drawn at all
            int shown = Math.Clamp((int)(64f - Math.Max(0f, down - 2f)), 1, 64);
            var at = Snap(center + new Vector2(-32f, -30f + down) * size);
            if (portrait != null)
            {
                Rectangle source = FaceOf(portrait, face);
                b.Draw(portrait, at, new Rectangle(source.X, source.Y, 64, shown), white * Math.Min(1f, rise * 2f), 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
            }
            else if (figure != null)
            {
                // somebody without a portrait: their own figure, larger
                Rectangle whole = piece ?? new Rectangle(0, 0, 16, 32);
                b.Draw(figure, Snap(center + new Vector2(-whole.Width, 26f - whole.Height * 2f + (whole.Height < 32 ? 0f : 8f) + down) * size), whole, white * Math.Min(1f, rise * 2f), 0f, Vector2.Zero, size * 2f, SpriteEffects.None, 1f);
            }
        }

        b.Draw(art.Sheet, corner, Frame(art, (frame + 3) % Frames, front: true), white, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
    }

    private static Vector2 Snap(Vector2 at) => new(MathF.Round(at.X), MathF.Round(at.Y));

    /// <summary>How large the wreath is while it appears: it goes a little too far and comes back.</summary>
    private static float Swell(float open)
    {
        float back = Math.Clamp(open / 0.6f, 0f, 1f) - 1f;
        return 1f + 2.7f * back * back * back + 1.7f * back * back;
    }

    // ------------------------------------------------------------------ the small one
    /// <summary>From the middle of the small window to the outside of its ring.</summary>
    internal const int SmallReach = 35;

    private const int SmallCell = 76, SmallHead = 46;
    private static readonly Dictionary<CloudMood, Texture2D> Rings = new();

    /// <summary>Only the head, in a small ring of cloud: for a corner where several people have to fit.</summary>
    internal static void DrawSmall(SpriteBatch b, NPC who, int face, SkyKind sky, CloudMood clouds, Vector2 center, float open, float strength, double now, float hop = 0f, float gauge = -1f, float scale = 1f)
        => DrawSmall(b, who.Portrait, who.Sprite?.Texture, face, sky, clouds, center, open, strength, now, hop, gauge, scale, Whole(who));

    /// <summary>The same with their pictures alone: for the cloud with the hat, that is nobody's neighbor.</summary>
    internal static void DrawSmall(SpriteBatch b, Texture2D? portrait, Texture2D? body, int face, SkyKind sky, CloudMood clouds, Vector2 center, float open, float strength, double now, float hop = 0f, float gauge = -1f, float scale = 1f, Rectangle? piece = null)
    {
        if (open <= 0f || strength <= 0f)
            return;
        float size = Swell(open) * scale, rise = Math.Clamp((open - 0.35f) / 0.65f, 0f, 1f);
        Color white = Color.White * strength;
        Vector2 corner = SmallSky(b, sky, center, size, white, now);

        // the head comes up from below, and what has not come up yet is not drawn
        int down = Math.Clamp((int)MathF.Round((1f - rise) * SmallHead + 1f - hop + MathF.Sin((float)now * 0.0021f) * 0.5f), 0, SmallHead);
        if (portrait != null && down < SmallHead)
        {
            Rectangle source = FaceOf(portrait, face);
            b.Draw(portrait, corner + new Vector2(0f, down * size), new Rectangle(source.X + 9, source.Y + 4, SmallHead, SmallHead - down), white, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        }
        else if (portrait == null && body != null)
        {
            Rectangle whole = piece ?? new Rectangle(0, 0, 16, 32);
            whole.Height = Math.Min(whole.Height, 24);
            b.Draw(body, Snap(center + new Vector2(-whole.Width, (whole.Height < 24 ? -14f : -26f) + down) * size), whole, white * rise, 0f, Vector2.Zero, size * 2f, SpriteEffects.None, 1f);
        }

        SmallRing(b, clouds, center, size, white, now);
        if (gauge >= 0f)
            Gauge(b, center, 24f * size, gauge, strength, now);
    }

    /// <summary>The same for the farmer, who has no portrait: their own head, with the hair and the face they wear.</summary>
    internal static void DrawSmall(SpriteBatch b, Farmer who, SkyKind sky, CloudMood clouds, Vector2 center, float open, float strength, double now, float hop = 0f, float scale = 1f)
    {
        if (open <= 0f || strength <= 0f)
            return;
        float size = Swell(open) * scale, rise = Math.Clamp((open - 0.35f) / 0.65f, 0f, 1f);
        Color white = Color.White * strength;
        SmallSky(b, sky, center, size, white, now);
        float down = (1f - rise) * 30f - hop + MathF.Sin((float)now * 0.0021f + 1f) * 0.5f;
        if (rise > 0.1f)
            who.FarmerRenderer.drawMiniPortrat(b, Snap(center + new Vector2(-24f, -20f + down) * size), 1f, 3f * size, 2, who, strength * rise);
        SmallRing(b, clouds, center, size, white, now);
    }

    private static Vector2 SmallSky(SpriteBatch b, SkyKind sky, Vector2 center, float size, Color white, double now)
    {
        Rectangle disc = SkyDisc.Frame(now);
        const int hidden = (SkyDisc.Size - SmallHead) / 2;
        Vector2 corner = Snap(center - new Vector2(SmallHead / 2f) * size);
        b.Draw(SkyDisc.Of(sky), corner, new Rectangle(disc.X + hidden, disc.Y + hidden, SmallHead, SmallHead), white, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        return corner;
    }

    private static void SmallRing(SpriteBatch b, CloudMood clouds, Vector2 center, float size, Color white, double now)
    {
        int frame = (int)(now / 210) % Frames;
        b.Draw(RingOf(clouds), Snap(center - new Vector2(SmallCell / 2f) * size), new Rectangle(frame % Columns * SmallCell, frame / Columns * SmallCell, SmallCell, SmallCell), white, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
    }

    private static Texture2D RingOf(CloudMood clouds)
    {
        if (Rings.TryGetValue(clouds, out Texture2D? ring) && !ring.IsDisposed)
            return ring;
        ring = new Texture2D(Game1.graphics.GraphicsDevice, SmallCell * Columns, SmallCell * (Frames / Columns));
        var brush = new CloudBrush(SmallCell, SmallCell);
        CloudInk ink = CloudMoods.Ink(clouds);
        const int puffs = 13;
        for (int frame = 0; frame < Frames; frame++)
        {
            float turn = frame / (float)Frames * MathF.Tau;
            brush.Clear();
            for (int i = 0; i < puffs; i++)
            {
                float angle = (i + Dice(i + 11) * 0.2f) / puffs * MathF.Tau;
                brush.Puff(SmallCell / 2f + MathF.Cos(angle) * 27.5f, SmallCell / 2f + MathF.Sin(angle) * 27f, 7.4f + Dice(i + 47) * 1.7f + MathF.Sin(turn + i * 1.7f) * 0.5f);
            }
            brush.Hole(SmallCell / 2f, SmallCell / 2f, 21.6f);
            brush.Ink(ink, SmallCell);
            ring.SetData(0, new Rectangle(frame % Columns * SmallCell, frame / Columns * SmallCell, SmallCell, SmallCell), brush.Pixels, 0, SmallCell * SmallCell);
        }
        return Rings[clouds] = ring;
    }

    // ------------------------------------------------------------------ the strength they have left
    private const int Ticks = 45;

    /// <summary>A row of lights around the window, open at the bottom: how much strength they have left, from 0 to 1.</summary>
    private static void Gauge(SpriteBatch b, Vector2 center, float radius, float filled, float strength, double now)
    {
        Color tone = filled < 0.25f ? new Color(255, 92, 84) : filled <= 0.5f ? new Color(255, 196, 66) : new Color(120, 226, 104);
        Color dark = new Color(34, 26, 54) * strength, empty = new Color(94, 84, 122) * strength;
        float beat = filled < 0.25f ? 0.65f + 0.35f * MathF.Sin((float)now * 0.012f) : 1f;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < Ticks; i++)
            {
                float way = MathF.PI * (0.77f + 1.46f * i / (Ticks - 1));
                int x = (int)MathF.Round(center.X + MathF.Cos(way) * radius), y = (int)MathF.Round(center.Y + MathF.Sin(way) * radius);
                if (pass == 0)
                    b.Draw(Game1.staminaRect, new Rectangle(x - 3, y - 3, 6, 6), dark);
                else
                    b.Draw(Game1.staminaRect, new Rectangle(x - 1, y - 1, 3, 3), (i + 0.5f) / Ticks <= filled ? tone * (strength * beat) : empty);
            }
        }
    }

    // ------------------------------------------------------------------ painting
    private static Art ArtOf(CloudMood clouds)
    {
        if (!Painted.TryGetValue(clouds, out Art? art) || art.Sheet.IsDisposed)
        {
            art = new Art { Sheet = new Texture2D(Game1.graphics.GraphicsDevice, Width * Columns, Height * (Frames * 2 / Columns)), Brush = new CloudBrush(Width, Height) };
            art.Sheet.SetData(new Color[art.Sheet.Width * art.Sheet.Height]);
            Painted[clouds] = art;
        }
        art.Brush ??= new CloudBrush(Width, Height);
        return art;
    }

    private static Rectangle Frame(Art art, int frame, bool front)
    {
        int cell = frame + (front ? Frames : 0);
        var place = new Rectangle(cell % Columns * Width, cell / Columns * Height, Width, Height);
        if (!art.Done[cell])
        {
            art.Done[cell] = true;
            foreach (var pair in Painted)
            {
                if (ReferenceEquals(pair.Value, art))
                    Paint(art, CloudMoods.Ink(pair.Key), frame, front, place);
            }
        }
        return place;
    }

    /// <summary>A repeatable number between 0 and 1 for a puff.</summary>
    private static float Dice(int n) => (n * 7919 + 104729) % 997 / 997f;

    private static void Paint(Art art, CloudInk ink, int frame, bool front, Rectangle place)
    {
        CloudBrush brush = art.Brush;
        float turn = frame / (float)Frames * MathF.Tau;
        brush.Clear();
        if (!front)
        {
            const int puffs = 18;
            for (int i = 0; i < puffs; i++)
            {
                float angle = (i + Dice(i) * 0.22f) / puffs * MathF.Tau;
                float r = 8f + Dice(i + 31) * 2.6f + MathF.Sin(turn + i * 1.7f) * 0.6f;
                brush.Puff(CenterX + MathF.Cos(angle) * 40f, CenterY + MathF.Sin(angle) * 39f, r);
            }
            brush.Hole(CenterX, CenterY, 35.4f);
            brush.Ink(ink, Height);
        }
        else
        {
            const int crown = 8, belly = 7;
            for (int i = 0; i < crown; i++)
            {
                float t = (i + 0.5f) / crown, hill = MathF.Sin(t * MathF.PI);
                brush.Puff(CenterX - 45f + t * 90f, CenterY + 37f - hill * 1.5f, 8.2f + Dice(i + 7) * 2.6f + MathF.Sin(turn + i * 2.1f) * 0.5f);
            }
            for (int i = 0; i < belly; i++)
            {
                float t = (i + 0.5f) / belly;
                brush.Puff(CenterX - 41f + t * 82f, CenterY + 47f, 7.2f + Dice(i + 53) * 2.2f + MathF.Sin(turn + 1f + i * 1.6f) * 0.5f);
            }
            brush.Puff(CenterX - 47f, CenterY + 43f, 8.4f);
            brush.Puff(CenterX + 47f, CenterY + 43f, 8.4f);
            brush.Block(CenterX - 42, CenterY + 33, 84, 16);
            brush.Ink(ink, CenterY + 31);
        }
        art.Sheet.SetData(0, place, brush.Pixels, 0, Width * Height);
    }
}
