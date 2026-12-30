using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>
/// Fireworks. Each of them is only the moment when it left the ground and a number, and where its sparks are is worked out when it
/// is drawn. There is always some time between two of them, and none of them lights up the whole screen.
/// </summary>
internal sealed class FireShow
{
    internal enum Kind { Ball, Ring, Willow, Figure }

    internal const string UpCue = "juxxan.valleybuddies_fire_up", PopCue = "juxxan.valleybuddies_fire_pop";
    private const double UpMs = 900;

    /// <summary>The least time between two of them, so that nothing flashes.</summary>
    private const double Apart = 430;

    private sealed class Shot
    {
        internal double At;
        internal Vector2 From, To;
        internal Kind Kind;
        internal Color One, Two;
        internal float Size;
        internal int Seed;
        internal (Vector2 At, Color Tone)[] Dots = Array.Empty<(Vector2, Color)>();
        internal bool HasGone, HasOpened;

        internal double Lasts => Kind switch { Kind.Willow => 3400, Kind.Figure => 4600, _ => 2300 };
    }

    private readonly List<Shot> _shots = new();
    private double _last = -10000;

    internal static readonly Color[] Party = { new(255, 96, 104), new(255, 206, 84), new(112, 226, 160), new(104, 190, 255), new(206, 140, 255), new(255, 150, 206) };

    internal bool IsOver => _shots.Count == 0;

    /// <summary>One more, as soon as the one before lets it.</summary>
    /// <param name="to">Where it opens, in the same measure as <paramref name="from"/>.</param>
    /// <param name="size">How far its sparks go.</param>
    internal void Add(double at, Vector2 from, Vector2 to, Kind kind, Color one, Color two, float size, (Vector2, Color)[]? dots = null)
    {
        at = Math.Max(at, _last + Apart);
        _last = at;
        _shots.Add(new Shot { At = at, From = from, To = to, Kind = kind, One = one, Two = two, Size = size, Seed = _shots.Count * 31 + (int)to.X, Dots = dots ?? Array.Empty<(Vector2, Color)>() });
    }

    /// <summary>The sounds, and whatever is over.</summary>
    internal void Tick(double now, float loud)
    {
        foreach (Shot shot in _shots)
        {
            if (!shot.HasGone && now >= shot.At)
            {
                shot.HasGone = true;
                LiveSound.Once(UpCue, 0.30f * loud, null, (shot.Seed % 5 - 2) * 0.06f);
            }
            if (!shot.HasOpened && now >= shot.At + UpMs)
            {
                shot.HasOpened = true;
                LiveSound.Once(PopCue, (shot.Kind == Kind.Figure ? 0.85f : 0.6f) * loud, null, (shot.Seed % 7 - 3) * 0.06f);
            }
        }
        _shots.RemoveAll(shot => now > shot.At + UpMs + shot.Lasts);
    }

    // ------------------------------------------------------------------ how they are drawn
    private static float Some(int i, int seed)
    {
        unchecked
        {
            uint mixed = (uint)(i * 374761393 + seed * 668265263);
            mixed = (mixed ^ mixed >> 13) * 1274126177;
            return (mixed >> 8 & 0xFFFF) / 65535f;
        }
    }

    /// <param name="spot">From the measure of the show to the window.</param>
    /// <param name="px">The side of a square on the window.</param>
    internal void Draw(SpriteBatch b, double now, Func<Vector2, Vector2> spot, int px, float strength = 1f)
    {
        void Dot(Vector2 at, float side, Color tone)
        {
            Vector2 on = spot(at);
            int wide = Math.Max(1, (int)MathF.Round(side * px));
            b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(on.X / px) * px - wide / 2, (int)MathF.Round(on.Y / px) * px - wide / 2, wide, wide), tone * strength);
        }

        foreach (Shot shot in _shots)
        {
            double age = now - shot.At;
            if (age < 0)
                continue;
            if (age < UpMs)
            {
                // a spark that climbs, and what falls behind it
                for (int i = 0; i < 9; i++)
                {
                    float t = (float)((age - i * 34) / UpMs);
                    if (t < 0f)
                        break;
                    float rise = 1f - (1f - t) * (1f - t);
                    Vector2 at = Vector2.Lerp(shot.From, shot.To, rise) + new Vector2(MathF.Sin(t * 9f + shot.Seed) * 1.4f + (Some(i, shot.Seed) - 0.5f) * i * 0.5f, i * 0.7f);
                    Dot(at, i == 0 ? 2f : 1f, Color.Lerp(new Color(255, 240, 200), shot.One, i / 9f) * (1f - i / 10f));
                }
                continue;
            }
            float past = (float)(age - UpMs), life = past / (float)shot.Lasts, seconds = past / 1000f;
            // a soft light around it, that never gets strong
            float glow = MathF.Max(0f, 1f - past / 1500f) * Math.Min(1f, past / 160f);
            if (glow > 0f)
                DuoInk.Soft(b, spot(shot.To), shot.Size * 3.4f * px, shot.Size * 3.2f * px, shot.One, 0.24f * glow * strength);
            if (shot.Kind == Kind.Figure)
            {
                DrawFigure(shot, past, life, Dot);
                continue;
            }
            int many = shot.Kind switch { Kind.Ring => 34, Kind.Willow => 46, _ => 66 };
            float open = 1f - MathF.Exp(-seconds * (shot.Kind == Kind.Willow ? 2.4f : 3.6f)), fall = shot.Kind == Kind.Willow ? 11f : 7f;
            int tail = shot.Kind == Kind.Willow ? 7 : 3;
            for (int i = 0; i < many; i++)
            {
                float way = shot.Kind == Kind.Ring ? i * MathF.Tau / many : i * 2.39996f + shot.Seed, far = shot.Kind == Kind.Ring ? 1f : MathF.Sqrt((i + 0.5f) / many) * (0.9f + 0.2f * Some(i, shot.Seed));
                var side = new Vector2(MathF.Cos(way), MathF.Sin(way) * (shot.Kind == Kind.Ring ? 0.42f : 1f)) * (far * shot.Size);
                bool isLate = life > 0.55f && Some(i, (int)(past / 90f) + shot.Seed) < (life - 0.45f) * 1.5f;
                if (isLate)
                    continue;
                Color tone = Color.Lerp(far > 0.62f || shot.Kind == Kind.Ring ? shot.Two : shot.One, new Color(255, 250, 236), MathF.Max(0f, 0.75f - past / 260f));
                float seen = life < 0.5f ? 1f : 1f - (life - 0.5f) * 1.9f;
                for (int k = 0; k < tail; k++)
                {
                    float before = Math.Max(0f, seconds - k * (shot.Kind == Kind.Willow ? 0.09f : 0.045f)), opened = 1f - MathF.Exp(-before * (shot.Kind == Kind.Willow ? 2.4f : 3.6f));
                    Vector2 at = shot.To + side * (k == 0 ? open : opened) + new Vector2(0f, fall * before * before);
                    Dot(at, k == 0 && life < 0.45f ? 2f : 1f, tone * (seen * (1f - k / (float)(tail + 1))));
                }
            }
        }
    }

    /// <summary>Sparks that fly to their place, stay there long enough to be read, and then fall.</summary>
    private static void DrawFigure(Shot shot, float past, float life, Action<Vector2, float, Color> dot)
    {
        float open = 1f - MathF.Pow(1f - Math.Clamp(past / 620f, 0f, 1f), 3f), falls = Math.Max(0f, past - 3300f) / 1000f, seen = life < 0.74f ? 1f : Math.Max(0f, 1f - (life - 0.74f) * 4f);
        for (int i = 0; i < shot.Dots.Length; i++)
        {
            (Vector2 to, Color tone) = shot.Dots[i];
            float own = Some(i, shot.Seed), shine = 0.82f + 0.18f * MathF.Sin(past * 0.006f + own * 9f);
            Vector2 at = shot.To + to * (shot.Size * open) + new Vector2((own - 0.5f) * 6f * falls, falls * falls * (9f + own * 12f));
            dot(at, open >= 1f && falls <= 0f ? shot.Size : Math.Max(1f, shot.Size * 0.7f), Color.Lerp(tone, new Color(255, 250, 236), MathF.Max(0f, 0.8f - past / 500f)) * (seen * shine));
        }
    }

    // ------------------------------------------------------------------ figures
    /// <summary>Five squares wide and seven tall, one row after another.</summary>
    private static readonly Dictionary<char, string> Letters = new()
    {
        ['A'] = "01110100011000111111100011000110001", ['B'] = "11110100011000111110100011000111110", ['C'] = "01111100001000010000100001000001111", ['D'] = "11110100011000110001100011000111110",
        ['E'] = "11111100001000011110100001000011111", ['F'] = "11111100001000011110100001000010000", ['G'] = "01111100001000010011100011000101111", ['H'] = "10001100011000111111100011000110001",
        ['I'] = "11111001000010000100001000010011111", ['J'] = "00111000100001000010000101001001100", ['K'] = "10001100101010011000101001001010001", ['L'] = "10000100001000010000100001000011111",
        ['M'] = "10001110111010110101100011000110001", ['N'] = "10001110011010110011100011000110001", ['O'] = "01110100011000110001100011000101110", ['P'] = "11110100011000111110100001000010000",
        ['Q'] = "01110100011000110001101011001001101", ['R'] = "11110100011000111110101001001010001", ['S'] = "01111100001000001110000010000111110", ['T'] = "11111001000010000100001000010000100",
        ['U'] = "10001100011000110001100011000101110", ['V'] = "10001100011000110001100010101000100", ['W'] = "10001100011000110101101011101110001", ['X'] = "10001100010101000100010101000110001",
        ['Y'] = "10001100010101000100001000010000100", ['Z'] = "11111000010001000100010001000011111", ['0'] = "01110100011001110101110011000101110", ['1'] = "00100011000010000100001000010001110",
        ['2'] = "01110100010000100010001000100011111", ['3'] = "11111000100010000010000011000101110", ['4'] = "00010001100101010010111110001000010", ['5'] = "11111100001111000001000011000101110",
        ['6'] = "00110010001000011110100011000101110", ['7'] = "11111000010001000100010000100001000", ['8'] = "01110100011000101110100011000101110", ['9'] = "01110100011000101111000010001001100",
        ['-'] = "00000000000000011111000000000000000", ['!'] = "00100001000010000100001000000000100"
    };

    /// <summary>A word made of lights, or nothing when it has a letter that cannot be written this way.</summary>
    internal static (Vector2, Color)[]? Word(string text, Color[] tones)
    {
        var dots = new List<(Vector2, Color)>();
        text = new string(text.Trim().ToUpperInvariant().Normalize(System.Text.NormalizationForm.FormD).Where(static letter => char.GetUnicodeCategory(letter) != System.Globalization.UnicodeCategory.NonSpacingMark || letter == '\u0303').ToArray());
        float pen = 0f;
        int which = 0;
        foreach (char letter in text)
        {
            if (letter == ' ')
            {
                pen += 4f;
                continue;
            }
            // the little wave over an N
            if (letter == '\u0303')
            {
                foreach ((float x, float y) in new[] { (-5f, -2f), (-4f, -3f), (-3f, -2f), (-2f, -3f) })
                    dots.Add((new Vector2(pen + x, y), tones[(which - 1) % tones.Length]));
                continue;
            }
            if (!Letters.TryGetValue(letter, out string? rows))
                return null;
            Color tone = tones[which++ % tones.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i] == '1')
                    dots.Add((new Vector2(pen + i % 5, i / 5), tone));
            }
            pen += 6f;
        }
        if (which == 0)
            return null;
        var middle = new Vector2((pen - 2f) / 2f, 3f);
        return dots.Select(dot => (dot.Item1 - middle, dot.Item2)).ToArray();
    }

    internal static float WidthOf((Vector2, Color)[] dots) => dots.Max(static dot => dot.Item1.X) - dots.Min(static dot => dot.Item1.X) + 1f;

    internal static (Vector2, Color)[] Heart(Color tone, Color light)
    {
        const int many = 46;
        return Enumerable.Range(0, many).Select(i =>
        {
            float t = i * MathF.Tau / many, s = MathF.Sin(t);
            return (new Vector2(16f * s * s * s, -(13f * MathF.Cos(t) - 5f * MathF.Cos(2f * t) - 2f * MathF.Cos(3f * t) - MathF.Cos(4f * t))) * 0.62f, i % 3 == 0 ? light : tone);
        }).ToArray();
    }

    /// <summary>Herself, made of lights: her own picture with a dot out of each two.</summary>
    internal static (Vector2, Color)[] Cloud()
    {
        var dots = new List<(Vector2, Color)>();
        var tones = new Color[HatArt.Cell * HatArt.Cell];
        foreach (string piece in new[] { "body0", "straw", "happy", "laugh" })
        {
            var part = new Color[tones.Length];
            HatArt.Sheet.GetData(0, HatArt.Piece(piece), part, 0, part.Length);
            for (int i = 0; i < part.Length; i++)
            {
                if (part[i].A > 120)
                    tones[i] = part[i];
            }
        }
        for (int y = 0; y < HatArt.Cell; y += 2)
        {
            for (int x = 0; x < HatArt.Cell; x += 2)
            {
                Color tone = tones[y * HatArt.Cell + x];
                if (tone.A > 120)
                    dots.Add((new Vector2((x - 24) / 2f, (y - 26) / 2f), Color.Lerp(tone, Color.White, 0.18f)));
            }
        }
        return dots.ToArray();
    }
}
