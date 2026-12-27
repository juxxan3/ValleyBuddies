using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.BellsAndWhistles;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Duo;

/// <summary>
/// The paint of the strikes: arcs of light, rings on the ground, a great wave, a hammer from the sky. Each sheet is painted
/// the first time it is needed, and all of them are thrown away with the game that used them.
/// </summary>
internal static class DuoInk
{
    internal enum Sheet { Slash, Shock, Hit, Runes, Void, Wave, Hammer, Mallet, Crack, Book, Flask, Bolt, Heart, Boom, Anvil, Pan, Tome, Letter, Rainbow }

    /// <summary>Size of one picture of each sheet, and how many there are.</summary>
    private static readonly (int Wide, int Tall, int Pictures)[] Sizes =
    {
        (64, 64, 6), (128, 64, 8), (40, 40, 5), (144, 72, 12), (112, 64, 8), (WaveWide, WaveTall, 4), (44, 62, 1), (44, 62, 1), (112, 56, 3), (20, 16, 8), (12, 15, 3), (40, 40, 1), (34, 32, 1), (56, 56, 9),
        (64, 40, 1), (44, 62, 1), (54, 66, 1), (9, 11, 9), (RainbowWide, RainbowTall, 10)
    };

    /// <summary>The wave goes to the right and repeats itself downwards; its edge is at this column.</summary>
    internal const int WaveWide = 112, WaveTall = 64, WaveFront = 92, RainbowWide = 202, RainbowTall = 102;

    private static readonly Texture2D?[] Painted = new Texture2D?[Sizes.Length];
    private static readonly Dictionary<(Texture2D Sheet, Rectangle Source), (Texture2D Texture, int Times)> Enlarged = new();

    internal static void Forget()
    {
        for (int i = 0; i < Painted.Length; i++)
        {
            Painted[i]?.Dispose();
            Painted[i] = null;
        }
        foreach ((Texture2D texture, int times) in Enlarged.Values)
        {
            if (times > 1)
                texture.Dispose();
        }
        Enlarged.Clear();
    }

    /// <summary>
    /// The same picture with each pixel cut in halves as many times as asked, and its stairs made round: for the things that are
    /// seen enormous. A picture that cannot be read comes back as it is. The last value is how many times larger it is now.
    /// </summary>
    internal static (Texture2D Texture, Rectangle Source, int Times) Enlarge(Texture2D sheet, Rectangle source, int halves)
    {
        if (halves < 1)
            return (sheet, source, 1);
        if (!Enlarged.TryGetValue((sheet, source), out (Texture2D Texture, int Times) known) || known.Texture.IsDisposed)
        {
            known = (sheet, 1);
            try
            {
                var pixels = new Color[source.Width * source.Height];
                sheet.GetData(0, source, pixels, 0, pixels.Length);
                var art = new DuoFace.Art(pixels, source.Width, source.Height);
                for (int i = 0; i < halves; i++)
                    art = DuoFace.Twice(art);
                var texture = new Texture2D(Game1.graphics.GraphicsDevice, art.Wide, art.Tall);
                texture.SetData(art.Pixels);
                known = (texture, 1 << halves);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[Duo] A picture could not be made larger: {ex.Message}", LogLevel.Trace);
            }
            Enlarged[(sheet, source)] = known;
        }
        return known.Times == 1 ? (sheet, source, 1) : (known.Texture, new Rectangle(0, 0, source.Width * known.Times, source.Height * known.Times), known.Times);
    }

    internal static int Pictures(Sheet sheet) => Sizes[(int)sheet].Pictures;

    private static Texture2D Of(Sheet sheet)
    {
        ref Texture2D? done = ref Painted[(int)sheet];
        if (done != null && !done.IsDisposed)
            return done;
        (int wide, int tall, int pictures) = Sizes[(int)sheet];
        // the second row of the slash is only its white heart
        var c = new SkyCanvas(wide * pictures, sheet == Sheet.Slash ? tall * 2 : tall);
        for (int i = 0; i < pictures; i++)
        {
            switch (sheet)
            {
                case Sheet.Slash: PaintSlash(c, i * wide, i); break;
                case Sheet.Shock: PaintShock(c, i * wide, i / (pictures - 1f)); break;
                case Sheet.Hit: PaintHit(c, i * wide, i); break;
                case Sheet.Runes: PaintRunes(c, i * wide, i / (float)pictures); break;
                case Sheet.Void: PaintVoid(c, i * wide, i / (float)pictures); break;
                case Sheet.Wave: PaintWave(c, i * wide, i); break;
                case Sheet.Hammer: PaintHammer(c, wood: false); break;
                case Sheet.Mallet: PaintHammer(c, wood: true); break;
                case Sheet.Crack: PaintCrack(c, i * wide, i); break;
                case Sheet.Book: PaintBook(c, i * wide, i); break;
                case Sheet.Flask: PaintFlask(c, i * wide, i); break;
                case Sheet.Bolt: c.Glow(19.5f, 19.5f, 20f, Color.White, 1f, 1.5f, 10); break;
                case Sheet.Heart: PaintHeart(c); break;
                case Sheet.Boom: PaintBoom(c, i * wide, i / (pictures - 1f)); break;
                case Sheet.Anvil: PaintAnvil(c); break;
                case Sheet.Pan: PaintPan(c); break;
                case Sheet.Tome: PaintTome(c); break;
                case Sheet.Rainbow: PaintRainbow(c, i * wide, i); break;
                case Sheet.Letter: Sign(c, i * wide + 2, 2, i, 1, new Color(255, 226, 130), new Color(96, 40, 40)); break;
            }
        }
        return done = c.Bake();
    }

    /// <summary>One picture by its center, on the screen.</summary>
    internal static void Draw(SpriteBatch b, Sheet sheet, int picture, Vector2 center, Color tone, float scale = 4f, float turn = 0f, bool flipX = false, bool flipY = false, int row = 0)
    {
        (int wide, int tall, int pictures) = Sizes[(int)sheet];
        var source = new Rectangle(Math.Clamp(picture, 0, pictures - 1) * wide, row * tall, wide, tall);
        SpriteEffects flip = (flipX ? SpriteEffects.FlipHorizontally : SpriteEffects.None) | (flipY ? SpriteEffects.FlipVertically : SpriteEffects.None);
        b.Draw(Of(sheet), new Vector2(MathF.Round(center.X), MathF.Round(center.Y)), source, tone, turn, new Vector2(wide / 2f, tall / 2f), scale, flip, 1f);
    }

    /// <summary>A picture that turns around a point of its own, like a hammer around its grip.</summary>
    internal static void DrawFrom(SpriteBatch b, Sheet sheet, Vector2 at, Vector2 grip, Color tone, float scale, float turn)
    {
        (Texture2D texture, Rectangle source) = Piece(sheet, 0);
        b.Draw(texture, at, source, tone, turn, grip, scale, SpriteEffects.None, 1f);
    }

    /// <summary>One picture as the game's own things are drawn: its texture and where it is in it.</summary>
    internal static (Texture2D Texture, Rectangle Source) Piece(Sheet sheet, int picture)
    {
        (int wide, int tall, int pictures) = Sizes[(int)sheet];
        return (Of(sheet), new Rectangle(Math.Clamp(picture, 0, pictures - 1) * wide, 0, wide, tall));
    }

    /// <summary>
    /// How strong a light may be when it covers the whole screen, when the faces leave and with the last blow. They are low on
    /// purpose: strong white screens more than three times in one second can hurt people with photosensitive epilepsy.
    /// </summary>
    internal const float Breath = 0.2f, LastBreath = 0.4f;

    /// <summary>A soft light this wide and this tall, by its center: a halo, a beam or the trail of something fast.</summary>
    internal static void Soft(SpriteBatch b, Vector2 center, float wide, float tall, Color light, float strength, float turn = 0f)
    {
        (int side, _, _) = Sizes[(int)Sheet.Bolt];
        b.Draw(Of(Sheet.Bolt), center, null, Glow(light, strength), turn, new Vector2(side / 2f), new Vector2(wide / side, tall / side), SpriteEffects.None, 1f);
    }

    /// <summary>An explosion in three tones; <paramref name="t"/> goes from 0 to 1.</summary>
    internal static void Boom(SpriteBatch b, Vector2 center, float t, Color light, Color deep, float scale, float turn = 0f)
    {
        if (t is <= 0f or >= 1f)
            return;
        int picture = (int)(t * Pictures(Sheet.Boom));
        Soft(b, center, 90f * scale, 90f * scale, light, 0.7f * (1f - t));
        Draw(b, Sheet.Boom, picture, center, Color.Lerp(deep, new Color(60, 52, 66), t) * (1f - t * 0.35f), scale * 1.14f, turn);
        Draw(b, Sheet.Boom, picture, center, Color.Lerp(light, deep, t * 0.8f), scale * 0.86f, turn + 0.9f);
        if (t < 0.62f)
            Draw(b, Sheet.Boom, picture, center, Color.Lerp(Color.White, light, t), scale * 0.56f, turn + 2.1f);
    }

    /// <summary>A tone that adds its light instead of covering what is behind.</summary>
    internal static Color Glow(Color tone, float strength) => new(tone.R / 255f * strength, tone.G / 255f * strength, tone.B / 255f * strength, 0f);

    // ------------------------------------------------------------------ lightning
    /// <summary>A crooked bolt from one point to another. The seed changes and it jumps.</summary>
    internal static void Lightning(SpriteBatch b, Vector2 from, Vector2 to, Color light, float strength, int seed, float wild = 26f, int thick = 4)
    {
        float length = Vector2.Distance(from, to), times = thick / 4f;
        int knees = Math.Clamp((int)(length / (44f * times)), 2, 14);
        Vector2 way = (to - from) / Math.Max(1f, length), side = new(-way.Y, way.X), last = from;
        for (int i = 1; i <= knees; i++)
        {
            float t = i / (float)knees, off = i == knees ? 0f : (SkyCanvas.Dice(i, seed, 5) - 0.5f) * 2f * wild;
            Vector2 next = from + (to - from) * t + side * off;
            Stroke(b, last, next, Glow(light, strength * 0.5f), 3 * thick);
            Stroke(b, last, next, Glow(light, strength), 2 * thick);
            Stroke(b, last, next, Color.White * strength, thick);
            if (i < knees && SkyCanvas.Dice(i, seed, 9) > 0.66f)
            {
                float turn = SkyCanvas.Dice(i, seed, 11) > 0.5f ? 0.8f : -0.8f;
                Vector2 branch = next + Vector2.Transform(way, Matrix.CreateRotationZ(turn)) * (times * (24f + 40f * SkyCanvas.Dice(i, seed, 13)));
                Stroke(b, next, branch, Glow(light, strength * 0.8f), thick);
            }
            last = next;
        }
    }

    /// <summary>A line of squares of this side, all on the grid of the art.</summary>
    internal static void Stroke(SpriteBatch b, Vector2 from, Vector2 to, Color tone, int side)
    {
        int steps = (int)(MathF.Max(MathF.Abs(to.X - from.X), MathF.Abs(to.Y - from.Y)) / 4f) + 1;
        for (int i = 0; i <= steps; i++)
        {
            Vector2 at = Vector2.Lerp(from, to, i / (float)steps);
            b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(at.X / 4f) * 4 - (side / 2 + 1) / 4 * 4, (int)MathF.Round(at.Y / 4f) * 4 - (side / 2 + 1) / 4 * 4, side, side), tone);
        }
    }

    // ------------------------------------------------------------------ large letters
    /// <summary>
    /// The pixel letters of the game, larger, with a dark edge. Returns how wide they are. A text drawn letter by letter says which
    /// one it is, so that all of them stand on the same line.
    /// </summary>
    internal static int Letters(SpriteBatch? b, string text, int x, int y, float larger, Color tone, Color edge, int shown = 999, string? whole = null)
    {
        float old = DevicePieces.LetterZoom;
        try
        {
            SpriteText.getWidthOfString("a");       // the letters of the language are ready
            old = DevicePieces.LetterZoom;
            DevicePieces.LetterZoom = old * larger;
            int wide = SpriteText.getWidthOfString(text), rim = Math.Max(2, (int)MathF.Round(2.6f * larger));
            if (b == null)
                return wide;
            if (HasOwnFont(out float top, out float bottom))
                y += (int)MathF.Round(Box(top, bottom) / 2f - MiddleOf(whole ?? text, (top + bottom) / 2f) * DevicePieces.RealLetterZoom - LineShift());
            for (int dy = -1; dy <= 2; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx != 0 || dy != 0)
                        SpriteText.drawString(b, text, x + dx * rim, y + dy * rim, shown, color: edge);
                }
            }
            SpriteText.drawString(b, text, x, y, shown, color: tone);
            return wide;
        }
        finally
        {
            DevicePieces.LetterZoom = old;
        }
    }

    internal static int LettersHeight(string text, float larger)
    {
        float old = DevicePieces.LetterZoom;
        try
        {
            SpriteText.getWidthOfString("a");
            old = DevicePieces.LetterZoom;
            DevicePieces.LetterZoom = old * larger;
            return HasOwnFont(out float top, out float bottom) ? (int)Box(top, bottom) : SpriteText.getHeightOfString(text);
        }
        finally
        {
            DevicePieces.LetterZoom = old;
        }
    }

    /// <summary>
    /// The largest size, about as large as wanted, at which a text fits in a place. Unless it would be much smaller, one that
    /// makes all the dots of the letters equal.
    /// </summary>
    internal static float Fitting(string text, float wanted, int widest, int tallest)
    {
        bool Fits(float size) => Letters(null, text, 0, 0, size, Color.White, Color.Black) <= widest && LettersHeight(text, size) <= tallest;

        float size = wanted;
        while (size > 0.4f && !Fits(size))
            size -= 0.05f;
        SpriteText.getWidthOfString("a");
        float dot = DevicePieces.LetterZoom, near = MathF.Round(size * dot) / dot;
        if (near > size && (near > size * 1.05f || !Fits(near)))
            near = MathF.Floor(size * dot) / dot;
        return near >= size * 0.74f ? near : size;
    }

    // Korean, Japanese and Chinese leave their empty space in other places than the Latin letters: each font is measured once and
    // each text once, so that "the middle" is the middle of what is seen in every language
    private static (LocalizedContentManager.LanguageCode Code, bool Smooth, bool Other, float Top, float Bottom)? _measured;
    private static readonly Dictionary<string, float> Middles = new();

    /// <summary>As much air around the letters as the Latin ones have.</summary>
    private static float Box(float top, float bottom) => (bottom - top) * DevicePieces.RealLetterZoom * 1.3f;

    /// <summary>The letters of the game's own font. Their class lives in a library that mods do not reference: it is only asked for two numbers.</summary>
    private static System.Collections.IDictionary? OwnLetters => typeof(SpriteText).GetField("characterMap")?.GetValue(null) as System.Collections.IDictionary;

    private static bool SpanOf(object? letter, out int top, out int bottom)
    {
        (top, bottom) = (0, 0);
        if (letter?.GetType().GetProperty("YOffset")?.GetValue(letter) is not int from || letter.GetType().GetProperty("Height")?.GetValue(letter) is not int tall || tall <= 0)
            return false;
        (top, bottom) = (from, from + tall);
        return true;
    }

    /// <summary>The middle of the letters of this text inside their line. Its signs only count when it has nothing else.</summary>
    private static float MiddleOf(string text, float usual)
    {
        if (Middles.TryGetValue(text, out float middle))
            return middle;
        if (Middles.Count > 200)
            Middles.Clear();
        int top = int.MaxValue, bottom = int.MinValue;
        System.Collections.IDictionary? letters = OwnLetters;
        for (int pass = 0; pass < 2 && bottom < top && letters != null; pass++)
        {
            foreach (char key in text)
            {
                if ((pass == 1 || char.IsLetterOrDigit(key)) && SpanOf(letters[key], out int from, out int to))
                    (top, bottom) = (Math.Min(top, from), Math.Max(bottom, to));
            }
        }
        return Middles[text] = bottom > top ? (top + bottom) / 2f : usual;
    }

    /// <summary>What the game itself moves a line before drawing it, in the languages with a font of their own.</summary>
    private static float LineShift()
    {
        float slack = (4f - DevicePieces.RealLetterZoom) * 4f, down = Math.Max(0f, slack);
        return LocalizedContentManager.CurrentLanguageCode switch
        {
            LocalizedContentManager.LanguageCode.ko => -8f,
            LocalizedContentManager.LanguageCode.zh => 4f - slack,
            LocalizedContentManager.LanguageCode.ja or LocalizedContentManager.LanguageCode.th => down - slack,
            LocalizedContentManager.LanguageCode.mod when LocalizedContentManager.CurrentModLanguage?.FontApplyYOffset == true => down - slack,
            _ => down
        };
    }

    /// <summary>Where the letters begin and end inside their line, in pixels of the font. False with the letters of the Latin sheet.</summary>
    private static bool HasOwnFont(out float top, out float bottom)
    {
        LocalizedContentManager.LanguageCode code = LocalizedContentManager.CurrentLanguageCode;
        (top, bottom) = (0f, 0f);
        if (LocalizedContentManager.CurrentLanguageLatin || DevicePieces.UsesEnglishFont || (code == LocalizedContentManager.LanguageCode.ru && !DevicePieces.UsesOtherFont))
            return false;
        if (_measured is not { } known || known.Code != code || known.Smooth != DevicePieces.UsesSmoothChinese || known.Other != DevicePieces.UsesOtherFont)
        {
            known = (code, DevicePieces.UsesSmoothChinese, DevicePieces.UsesOtherFont, 0f, 0f);
            Middles.Clear();
            var tops = new List<int>();
            var bottoms = new List<int>();
            bool isEastern = code is LocalizedContentManager.LanguageCode.ko or LocalizedContentManager.LanguageCode.ja or LocalizedContentManager.LanguageCode.zh;
            if (OwnLetters is { } letters)
            {
                foreach (System.Collections.DictionaryEntry letter in letters)
                {
                    if (letter.Key is not char key || !char.IsLetter(key) || (isEastern && key < 0x2E80) || !SpanOf(letter.Value, out int from, out int to))
                        continue;
                    tops.Add(from);
                    bottoms.Add(to);
                    if (tops.Count >= 400)
                        break;
                }
            }
            if (tops.Count > 0)
            {
                tops.Sort();
                bottoms.Sort();
                (known.Top, known.Bottom) = (tops[tops.Count / 5], bottoms[bottoms.Count * 4 / 5]);
            }
            _measured = known;
        }
        (top, bottom) = (known.Top, known.Bottom);
        return bottom > top;
    }

    // ------------------------------------------------------------------ painting
    /// <summary>A crescent of light: it opens in three pictures and frays in the other three.</summary>
    private static void PaintSlash(SkyCanvas c, int left, int picture)
    {
        const float r = 27f, start = -2.5f, sweep = 3.5f;
        float head = Math.Min(1f, (picture + 1) / 3f), tail = Math.Max(0f, (picture - 2) / 3.6f);
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                float dx = x - 31.5f, dy = y - 31.5f, d = MathF.Sqrt(dx * dx + dy * dy), a = MathF.Atan2(dy, dx) - start;
                while (a < 0f)
                    a += MathF.Tau;
                float t = a / sweep;
                if (t > head || t < tail)
                    continue;
                float along = (t - tail) / Math.Max(0.01f, head - tail), fat = 10.5f * MathF.Pow(MathF.Sin(MathF.Min(1f, along) * MathF.PI * 0.92f), 0.75f) * (1f - tail * 0.7f);
                float inside = (r - d) / Math.Max(0.5f, fat);
                if (inside is < 0f or > 1f)
                    continue;
                float strength = MathF.Pow(1f - inside, 0.7f) * (1f - tail * 0.5f);
                c.Mix(left + x, y, Color.White, SkyCanvas.Step(strength, 5, x, y));
                if (inside < 0.34f)
                    c.Mix(left + x, 64 + y, Color.White, SkyCanvas.Step(1f - inside / 0.34f * 0.5f, 4, x, y) * (1f - tail * 0.8f));
            }
        }
    }

    /// <summary>A ring that opens on the ground, seen from the height the game looks from.</summary>
    private static void PaintShock(SkyCanvas c, int left, float t)
    {
        float r = 10f + 52f * (1f - (1f - t) * (1f - t)), fat = 11f * (1f - t) + 2.4f, fade = 1f - t * t;
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 128; x++)
            {
                float dx = x - 63.5f, dy = (y - 31.5f) * 2f, d = MathF.Sqrt(dx * dx + dy * dy), rim = (r - d) / fat;
                float strength = rim is >= 0f and < 1f ? MathF.Pow(1f - rim, 1.4f) : 0f;
                float second = (r * 0.68f - d) / (fat * 0.7f);
                if (second is >= 0f and < 1f)
                    strength = Math.Max(strength, (1f - second) * 0.45f);
                if (strength > 0f)
                    c.Mix(left + x, y, Color.White, SkyCanvas.Step(strength * fade, 6, x, y));
            }
        }
    }

    /// <summary>The star of a blow in a comic.</summary>
    private static void PaintHit(SkyCanvas c, int left, int picture)
    {
        float grow = picture switch { 0 => 0.5f, 1 => 0.92f, 2 => 1f, 3 => 1f, _ => 0.96f }, hole = picture switch { 0 or 1 => 0f, 2 => 0.34f, 3 => 0.66f, _ => 0.86f };
        for (int y = 0; y < 40; y++)
        {
            for (int x = 0; x < 40; x++)
            {
                float dx = x - 19.5f, dy = y - 19.5f, d = MathF.Sqrt(dx * dx + dy * dy), a = MathF.Atan2(dy, dx) * 8f / MathF.Tau;
                float tooth = MathF.Abs(a - MathF.Round(a)) * 2f, r = MathHelper.Lerp(19.6f, 7f, MathF.Pow(tooth, 0.52f)) * grow;
                if (((int)MathF.Round(a) & 1) != 0)
                    r *= 0.7f;
                if (d < r && d >= r * hole)
                    c.Put(left + x, y, d < r - 2.4f && picture < 3 ? Color.White : new Color(220, 220, 220));
            }
        }
    }

    /// <summary>Two rings with a star of six points that turns between them, and signs nobody reads.</summary>
    private static void PaintRunes(SkyCanvas c, int left, float t)
    {
        Vector2 At(float angle, float r) => new(left + 71.5f + MathF.Cos(angle) * r, 35.5f + MathF.Sin(angle) * r * 0.5f);
        void Ring(float r, float strength)
        {
            Vector2 last = At(0f, r);
            for (int i = 1; i <= 72; i++)
            {
                Vector2 next = At(i / 72f * MathF.Tau, r);
                c.Line(last.X, last.Y, next.X, next.Y, Color.White, strength);
                last = next;
            }
        }

        for (int y = 0; y < 72; y++)
        {
            for (int x = 0; x < 144; x++)
            {
                float dx = x - 71.5f, dy = (y - 35.5f) * 2f, d = MathF.Sqrt(dx * dx + dy * dy) / 70f;
                if (d < 1f)
                    c.Mix(left + x, y, Color.White, SkyCanvas.Step(0.1f + 0.2f * d * d, 8, x, y));
            }
        }
        Ring(70f, 1f);
        Ring(68f, 0.5f);
        Ring(54f, 0.85f);
        float turn = t * MathF.Tau / 6f;
        for (int k = 0; k < 6; k++)
        {
            Vector2 a = At(turn + k * MathF.Tau / 6f, 53f), e = At(turn + (k + 2) * MathF.Tau / 6f, 53f);
            c.Line(a.X, a.Y, e.X, e.Y, Color.White, 0.8f);
            Vector2 knot = At(turn + k * MathF.Tau / 6f, 53f);
            c.Disc(knot.X, knot.Y, 2.4f, Color.White);
        }
        Ring(20f, 0.7f);
        for (int k = 0; k < 12; k++)
        {
            float a = -turn + k * MathF.Tau / 12f;
            Vector2 low = At(a, 57f), high = At(a, 65f), arm = At(a + 0.07f, 61f + k % 3), foot = At(a - 0.06f, 59f + k % 2 * 3);
            c.Line(low.X, low.Y, high.X, high.Y, Color.White, 0.95f);
            c.Line(arm.X, arm.Y, high.X, high.Y, Color.White, 0.95f);
            if (k % 2 == 0)
                c.Line(foot.X, foot.Y, low.X, low.Y, Color.White, 0.95f);
        }
    }

    /// <summary>A hole in the floor with arms that turn into it.</summary>
    private static void PaintVoid(SkyCanvas c, int left, float t)
    {
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 112; x++)
            {
                float dx = x - 55.5f, dy = (y - 31.5f) * 1.75f, d = MathF.Sqrt(dx * dx + dy * dy) / 55f;
                if (d >= 1f)
                    continue;
                float a = MathF.Atan2(dy, dx), arms = 0.5f + 0.5f * MathF.Cos(3f * (a + MathF.Pow(1f - d, 0.7f) * 4.4f) + t * MathF.Tau);
                float body = Math.Clamp((0.62f - d) / 0.12f, 0f, 1f), smoke = arms * MathF.Pow(1f - d, 0.55f) * Math.Clamp((1f - d) / 0.2f, 0f, 1f);
                if (body > 0f && SkyCanvas.Step(body, 4, x, y) > 0f)
                    c.Mix(left + x, y, Color.Black, SkyCanvas.Step(body, 4, x, y));
                float strength = SkyCanvas.Step(Math.Clamp(smoke * (d > 0.3f ? 1f : d / 0.3f), 0f, 1f), 6, x, y);
                if (strength > 0f)
                    c.Mix(left + x, y, arms > 0.82f && d > 0.36f ? new Color(236, 200, 255) : new Color(140, 74, 214), strength * 0.95f);
            }
        }
    }

    /// <summary>
    /// A great wave as it is seen from above, in the manner of the old prints: two rows of round foam in front, long stripes
    /// that climb to them, and the deep water behind. Everything in it repeats every 64 rows, so one is put under another.
    /// </summary>
    private static void PaintWave(SkyCanvas c, int left, int picture)
    {
        float phase = picture / 4f * MathF.Tau;
        Color ink = new(18, 58, 112), deep = new(22, 74, 146), body = new(36, 116, 192), light = new(92, 184, 232), pale = new(178, 232, 248), foam = new(224, 246, 252);
        for (int y = 0; y < WaveTall; y++)
        {
            float v = y / (float)WaveTall * MathF.Tau, bend = 4f * MathF.Sin(v) + 2f * MathF.Sin(v * 2f + 1.1f);
            // four round lumps of foam, and four more behind them, in the gaps
            float front = WaveFront + bend - 3f + 8f * MathF.Sqrt(MathF.Abs(MathF.Sin(v * 2f + 0.35f))) + 1.2f * MathF.Sin(phase + v * 2f);
            float second = WaveFront + bend - 13f + 7f * MathF.Sqrt(MathF.Abs(MathF.Cos(v * 2f + 0.35f)));
            float ragged = 12f + 3f * MathF.Sin(v * 4f + 1f) + 2f * MathF.Sin(v * 8f), thick = 1f + 0.35f * MathF.Sin(v + 0.8f);
            for (int x = 0; x < WaveWide; x++)
            {
                float d = front - x, back = second - x, water = back - ragged, e = WaveFront + bend - x;
                if (d < 0f)
                {
                    // the shadow of all that water
                    if (d > -9f)
                        c.Mix(left + x, y, Color.Black, SkyCanvas.Step(0.42f * (1f + d / 9f), 5, x, y));
                    continue;
                }
                float stripe = v * 3f / MathF.Tau + 0.1f * MathF.Sin(e * 0.055f + phase + MathF.Sin(v) * 1.4f) + 0.07f * MathF.Sin(e * 0.12f - v) - 0.95f * (1f - MathF.Exp(-e / 52f)) + 3.12f;
                stripe -= MathF.Floor(stripe);
                float thin = (1f - 0.5f * Math.Clamp((e - 20f) / 60f, 0f, 1f)) * thick, fade = Math.Clamp((WaveWide - 12f - d) / 24f, 0f, 1f);
                Color tone = d < 1.3f ? ink
                    : d < 3f ? foam
                    : back < 0f ? Color.White
                    : back < 1.3f ? light
                    : back < 4.2f ? foam
                    : water < 0f ? (x * 7 + y * 13) % 23 > 1 ? Color.White : pale
                    : water < 2.4f || stripe < 0.1f * thin ? pale
                    : stripe < 0.3f * thin ? light
                    : stripe > 0.6f ? deep
                    : stripe is > 0.4f and < 0.43f && (int)(e / 7f) % 3 == 0 ? light : body;
                if (fade > 0f)
                    c.Mix(left + x, y, tone, fade >= 1f ? 1f : SkyCanvas.Step(fade, 6, x, y));
            }
        }
    }

    /// <summary>The seven colors of a rainbow, from the outside.</summary>
    internal static readonly Color[] Seven = { new(238, 72, 80), new(250, 146, 62), new(255, 222, 92), new(104, 214, 108), new(84, 170, 248), new(106, 108, 230), new(184, 110, 230) };

    /// <summary>Half a rainbow: seven pictures in which it grows from the left to the right, and three in which it leaves the same way.</summary>
    private static void PaintRainbow(SkyCanvas c, int left, int picture)
    {
        float grown = picture < 6 ? (picture + 1) / 7f : 2f, gone = picture < 7 ? -1f : (picture - 6) * 0.27f;
        for (int y = 0; y < RainbowTall; y++)
        {
            for (int x = 0; x < RainbowWide; x++)
            {
                float dx = x - (RainbowWide - 1) / 2f, dy = RainbowTall - y, r = MathF.Sqrt(dx * dx + dy * dy), along = 1f - MathF.Atan2(dy, dx) / MathF.PI, inside = RainbowTall - 2f - r;
                if (inside is < -1.4f or > 37.4f)
                    continue;
                float grain = (SkyCanvas.Check(x, y) - 0.5f) * 0.1f;
                if (along > grown + grain || along < gone + grain)
                    continue;
                int band = Math.Clamp((int)(inside / 5.2f), 0, Seven.Length - 1);
                float within = inside - band * 5.2f;
                if (inside is < 0f or > 36f)
                {
                    // the light around it
                    if (SkyCanvas.Check(x, y) > 0.5f)
                        c.Mix(left + x, y, Color.White, 0.5f);
                    continue;
                }
                Color tone = within < 1f ? Color.Lerp(Seven[band], Color.White, 0.4f) : within > 4.2f && SkyCanvas.Check(x, y) > 0.5f && band < 6 ? Seven[band + 1] : Seven[band];
                c.Put(left + x, y, tone);
            }
        }
    }

    /// <summary>The anvil of a smithy: its horn, its waist, its feet, and a golden mark.</summary>
    private static void PaintAnvil(SkyCanvas c)
    {
        Color ink = new(28, 26, 48), dark = new(62, 68, 102), mid = new(104, 114, 152), light = new(160, 174, 208), shine = new(238, 244, 255);
        (float From, float To) Row(int y)
        {
            float from = y < 4 ? 16f : y < 15 ? 1f + 17f * MathF.Pow((y - 4) / 11f, 1.7f) : y < 20 ? 18f + (y - 15) * 1.1f : y < 28 ? 23.5f : y < 34 ? 23.5f - (y - 28) * 2.4f : 9f;
            float to = y < 10 ? 62f : y < 15 ? 62f - (y - 10) * 3.4f : y < 20 ? 45f - (y - 15) * 0.8f : y < 28 ? 41f : y < 34 ? 41f + (y - 28) * 2.4f : 55f;
            return (from, to);
        }

        for (int y = 1; y < 39; y++)
        {
            (float from, float to) = Row(y);
            (float overFrom, float overTo) = y > 1 ? Row(y - 1) : (99f, -1f);
            (float underFrom, float underTo) = y < 38 ? Row(y + 1) : (99f, -1f);
            for (int x = (int)from; x <= to; x++)
            {
                // the feet are open in the middle
                if (y > 35 && x is > 25 and < 39)
                    continue;
                bool rim = x < from + 1f || x > to - 1f || x < overFrom || x > overTo || x < underFrom || x > underTo || y > 34 && x is > 23 and < 41 && (y == 35 || x is 25 or 39);
                float across = (x - from) / Math.Max(1f, to - from);
                Color tone = y < 4 ? shine : y < 6 ? light : across < 0.16f ? light : across < 0.62f ? mid : dark;
                if (y is > 12 and < 18 && SkyCanvas.Check(x, y) > 0.5f)
                    tone = dark;
                c.Put(x, y, rim ? ink : tone);
            }
        }
        c.Disc(32f, 24f, 5f, ink);
        c.Disc(32f, 24f, 3.9f, new Color(255, 190, 80));
        c.Line(30, 24, 34, 24, ink);
        c.Line(32, 22, 32, 26, ink);
    }

    /// <summary>A frying pan that has seen many breakfasts.</summary>
    private static void PaintPan(SkyCanvas c)
    {
        Color ink = new(24, 22, 36), dark = new(56, 56, 78), mid = new(82, 84, 110), light = new(136, 142, 172), shine = new(220, 228, 246);
        c.Block(18, 38, 8, 24, ink);
        c.Block(19, 40, 6, 21, new Color(122, 70, 36));
        c.Block(20, 40, 2, 21, new Color(182, 116, 60));
        c.Block(17, 37, 10, 5, ink);
        c.Block(18, 38, 8, 3, light);
        c.Block(21, 56, 2, 3, ink);
        for (int y = 0; y < 42; y++)
        {
            for (int x = 0; x < 44; x++)
            {
                float dx = x - 21.5f, dy = y - 20.5f, d = MathF.Sqrt(dx * dx + dy * dy), lit = -(dx + dy) / 28f;
                if (d > 20.8f)
                    continue;
                Color tone = d > 19.4f ? ink : d > 16.2f ? lit > 0.55f ? shine : lit > -0.1f ? light : mid : d > 15f ? ink : lit > 0.3f + (SkyCanvas.Check(x, y) - 0.5f) * 0.25f ? mid : dark;
                if (d is > 11.4f and < 13.2f && lit > 0.62f)
                    tone = shine;
                c.Put(x, y, tone);
            }
        }
    }

    /// <summary>The largest book of the library, with the mark that it gives.</summary>
    private static void PaintTome(SkyCanvas c)
    {
        Color ink = new(56, 18, 30), dark = new(124, 28, 44), cover = new(186, 48, 56), light = new(228, 96, 84), gold = new(255, 206, 96), page = new(250, 240, 212), line = new(208, 188, 150);
        // the pages, that are seen on the right and below
        c.Block(4, 4, 50, 62, ink);
        c.Block(6, 6, 47, 59, page);
        for (int y = 8; y < 64; y += 3)
            c.Block(50, y, 3, 1, line);
        for (int x = 8; x < 52; x += 3)
            c.Block(x, 62, 1, 3, line);
        c.Block(0, 0, 50, 62, ink);
        c.Block(1, 1, 48, 60, cover);
        c.Block(1, 1, 48, 2, light);
        c.Block(1, 57, 48, 4, dark);
        // the spine with its ribs
        c.Block(1, 1, 8, 60, dark);
        c.Block(9, 1, 1, 60, ink);
        for (int y = 7; y < 58; y += 12)
        {
            c.Block(1, y, 8, 3, gold);
            c.Block(1, y + 2, 8, 1, new Color(206, 140, 50));
        }
        // a golden frame with its corners
        c.Block(13, 4, 33, 1, gold);
        c.Block(13, 55, 33, 1, gold);
        c.Block(13, 4, 1, 52, gold);
        c.Block(45, 4, 1, 52, gold);
        for (int i = 0; i < 7; i++)
        {
            c.Block(10, 1 + i, 7 - i, 1, gold);
            c.Block(42 + i, 1 + i, 7 - i, 1, gold);
            c.Block(10, 60 - i, 7 - i, 1, gold);
            c.Block(42 + i, 60 - i, 7 - i, 1, gold);
        }
        c.Disc(29.5f, 29.5f, 15f, ink);
        c.Disc(29.5f, 29.5f, 13.6f, gold);
        c.Disc(29.5f, 29.5f, 12f, page);
        Sign(c, 19, 23, 0, 2, new Color(206, 44, 48), null);
        Sign(c, 31, 23, 8, 2, new Color(206, 44, 48), null);
    }

    /// <summary>Letters and numbers of a blackboard, five by seven: A B C Z 2 3 ? ! and a cross.</summary>
    private static readonly byte[][] Signs =
    {
        new byte[] { 14, 17, 17, 31, 17, 17, 17 }, new byte[] { 30, 17, 17, 30, 17, 17, 30 }, new byte[] { 15, 16, 16, 16, 16, 16, 15 }, new byte[] { 31, 1, 2, 4, 8, 16, 31 }, new byte[] { 14, 17, 1, 6, 8, 16, 31 },
        new byte[] { 30, 1, 1, 14, 1, 1, 30 }, new byte[] { 14, 17, 1, 6, 4, 0, 4 }, new byte[] { 4, 4, 4, 4, 4, 0, 4 }, new byte[] { 0, 4, 4, 31, 4, 4, 0 }
    };

    private static void Sign(SkyCanvas c, int left, int top, int which, int size, Color tone, Color? edge)
    {
        for (int pass = edge == null ? 1 : 0; pass < 2; pass++)
        {
            for (int y = 0; y < 7; y++)
            {
                for (int x = 0; x < 5; x++)
                {
                    if ((Signs[which][y] >> (4 - x) & 1) == 0)
                        continue;
                    if (pass == 0)
                        c.Block(left + x * size - 1, top + y * size - 1, size + 2, size + 2, edge!.Value);
                    else
                        c.Block(left + x * size, top + y * size, size, size, tone);
                }
            }
        }
    }

    private static void PaintHammer(SkyCanvas c, bool wood)
    {
        Color ink = wood ? new Color(62, 28, 16) : new Color(28, 26, 48), dark = wood ? new Color(134, 74, 34) : new Color(74, 82, 118), mid = wood ? new Color(186, 112, 52) : new Color(122, 134, 172),
            light = wood ? new Color(226, 158, 82) : new Color(176, 190, 220), shine = wood ? new Color(250, 208, 130) : new Color(238, 244, 255);
        // the handle, with its leather
        c.Block(18, 24, 8, 37, ink);
        c.Block(19, 25, 6, 35, new Color(122, 70, 36));
        c.Block(20, 25, 2, 35, new Color(182, 116, 60));
        for (int y = 42; y < 58; y += 4)
            c.Block(19, y, 6, 2, new Color(76, 38, 30));
        // the head
        c.Block(2, 2, 40, 26, ink);
        c.Block(1, 5, 42, 20, ink);
        for (int y = 3; y < 27; y++)
        {
            for (int x = 2; x < 42; x++)
            {
                if ((x < 3 || x > 40) && (y < 6 || y > 23))
                    continue;
                float down = (y - 3) / 23f;
                Color tone = down < 0.1f ? shine : down < 0.36f ? light : down < 0.7f ? mid : dark;
                if (down is > 0.3f and < 0.42f && SkyCanvas.Check(x, y) > 0.5f)
                    tone = mid;
                if (wood && (y * 3 + (int)(MathF.Sin(x * 0.35f) * 2.2f)) % 11 == 0)
                    tone = dark;
                c.Put(x, y, tone);
            }
        }
        // two bands and a stamp
        for (int side = 0; side < 2; side++)
        {
            int x = side == 0 ? 6 : 33;
            c.Block(x, 2, 5, 26, ink);
            c.Block(x + 1, 3, 3, 24, wood ? new Color(122, 134, 172) : new Color(226, 160, 60));
            c.Block(x + 1, 3, 1, 24, wood ? new Color(210, 220, 240) : new Color(255, 222, 130));
        }
        c.Disc(21.5f, 15f, 5.4f, ink);
        c.Disc(21.5f, 15f, 4.2f, wood ? new Color(226, 160, 60) : new Color(255, 190, 80));
        c.Line(19, 15, 24, 15, ink);
        c.Line(21, 12, 21, 18, ink);
    }

    private static void PaintCrack(SkyCanvas c, int left, int picture)
    {
        const int arms = 11;
        for (int k = 0; k < arms; k++)
        {
            float a = (k + SkyCanvas.Dice(k, 1, 2) * 0.7f) / arms * MathF.Tau, long_ = (20f + 34f * SkyCanvas.Dice(k, 3, 2)) * (0.45f + picture * 0.275f), x = left + 55.5f, y = 27.5f;
            for (float r = 0f; r < long_; r += 6f)
            {
                a += (SkyCanvas.Dice(k, (int)r, 8) - 0.5f) * 0.9f;
                float nx = x + MathF.Cos(a) * 6f, ny = y + MathF.Sin(a) * 3f;
                c.Line(x, y, nx, ny, Color.White);
                if (r < long_ * 0.45f)
                    c.Line(x, y + 1f, nx, ny + 1f, Color.White);
                (x, y) = (nx, ny);
            }
        }
        c.Glow(left + 55.5f, 27.5f, 16f, Color.White, 0.9f, 1.2f, 5, squash: 2f);
    }

    /// <summary>A ragged ball that swells, breaks from the inside and is gone.</summary>
    private static void PaintBoom(SkyCanvas c, int left, float t)
    {
        float r = 27f * (0.42f + 0.58f * (1f - (1f - t) * (1f - t))), hole = Math.Max(0f, (t - 0.34f) / 0.66f) * 1.06f;
        for (int y = 0; y < 56; y++)
        {
            for (int x = 0; x < 56; x++)
            {
                float dx = x - 27.5f, dy = y - 27.5f, d = MathF.Sqrt(dx * dx + dy * dy) / r, a = MathF.Atan2(dy, dx);
                // lobes around it, and lumps all over
                float lobes = 0.86f + 0.1f * MathF.Cos(a * 7f + t * 1.4f) + 0.07f * MathF.Cos(a * 3f - 1.1f), lump = SkyCanvas.Noise(x / 6f, y / 6f, 91) - 0.5f;
                if (d > lobes + lump * 0.16f || d + lump * 0.5f < hole)
                    continue;
                float rim = d / lobes;
                c.Put(left + x, y, rim > 0.86f ? new Color(214, 214, 214) : Color.White);
            }
        }
    }

    private static readonly Color[] Covers = { new(196, 58, 52), new(52, 104, 190), new(66, 146, 80), new(160, 82, 176) };

    /// <summary>A book that flies with its covers: open wide, and closing.</summary>
    private static void PaintBook(SkyCanvas c, int left, int picture)
    {
        Color cover = Covers[picture / 2], ink = SkyCanvas.Shade(cover, 0.4f);
        bool up = picture % 2 == 0;
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < 9; i++)
            {
                int x = left + 9 + (side > 0 ? 1 + i : -i), y = up ? 9 - i * 7 / 8 : 6 + i * 5 / 8;
                c.Block(x, y - 1, 1, 7, ink);
                c.Block(x, y, 1, 5, i > 6 ? cover : i % 3 == 2 ? new Color(222, 206, 176) : new Color(252, 244, 220));
                c.Put(x, y + 4, cover);
            }
        }
        c.Block(left + 9, up ? 8 : 5, 2, 7, ink);
    }

    private static readonly Color[] Brews = { new(140, 240, 90), new(240, 90, 200), new(90, 200, 250) };

    private static void PaintFlask(SkyCanvas c, int left, int picture)
    {
        Color brew = Brews[picture], ink = new(40, 48, 78);
        c.Block(left + 4, 0, 4, 2, new Color(168, 110, 66));
        c.Block(left + 3, 2, 6, 1, ink);
        c.Block(left + 4, 3, 4, 3, new Color(214, 236, 248));
        c.Disc(left + 5.5f, 9.5f, 5.6f, ink);
        c.Disc(left + 5.5f, 9.5f, 4.5f, new Color(214, 236, 248));
        for (int y = 9; y < 14; y++)
        {
            for (int x = 1; x < 11; x++)
            {
                if ((x - 5.5f) * (x - 5.5f) + (y - 9.5f) * (y - 9.5f) < 19f)
                    c.Put(left + x, y, y == 9 ? Color.Lerp(brew, Color.White, 0.5f) : brew);
            }
        }
        c.Put(left + 3, 7, Color.White);
        c.Put(left + 3, 8, Color.White);
    }

    private static void PaintHeart(SkyCanvas c)
    {
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 34; x++)
            {
                float px = (x - 16.5f) / 14f, py = -(y - 13.5f) / 14f, h = px * px + py * py - 0.62f, f = h * h * h - px * px * py * py * py;
                if (f < 0.012f)
                    c.Put(x, y, f > -0.018f ? new Color(120, 20, 50) : px is < -0.25f and > -0.62f && py is > 0.2f and < 0.6f ? Color.White : py < -0.35f ? new Color(206, 40, 72) : new Color(255, 88, 108));
            }
        }
    }
}
