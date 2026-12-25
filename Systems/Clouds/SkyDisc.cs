using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>The skies that can be seen through the round window behind a portrait.</summary>
internal enum SkyKind { Dawn, Day, Sunset, Night, Rain, Storm, Snow, Cave, Home }

/// <summary>
/// A round window to the sky of this very moment: the hour, the weather and the season of the place, painted once in eight
/// moving frames with the few tones and the checkered shading of the game's own art.
/// </summary>
internal static class SkyDisc
{
    /// <summary>Side of the window, in painted pixels.</summary>
    internal const int Size = 78;

    private const int Frames = 8;
    private const float Radius = 37.4f;

    private static readonly Dictionary<int, Texture2D> Painted = new();

    private static readonly int[] Checker = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    /// <summary>The sky over a place right now.</summary>
    internal static SkyKind Over(GameLocation? place)
    {
        if (place == null)
            return SkyKind.Day;
        if (place is MineShaft or VolcanoDungeon || place.NameOrUniqueName is "Mine" or "SkullCave" or "BugLand" or "Sewer")
            return SkyKind.Cave;
        if (!place.IsOutdoors)
            return Game1.timeOfDay >= 2000 ? SkyKind.Night : SkyKind.Home;
        if (LocationClimateHelper.IsLightningEffectively(place))
            return SkyKind.Storm;
        if (LocationClimateHelper.IsRainingEffectively(place))
            return SkyKind.Rain;
        if (Game1.isDarkOut(place))
            return SkyKind.Night;
        if (LocationClimateHelper.IsSnowingEffectively(place))
            return SkyKind.Snow;
        if (Game1.isStartingToGetDarkOut(place))
            return SkyKind.Sunset;
        return Game1.timeOfDay < 730 ? SkyKind.Dawn : SkyKind.Day;
    }

    /// <summary>The mood of the clouds that go with a sky.</summary>
    internal static CloudMood CloudsOf(SkyKind sky) => sky switch
    {
        SkyKind.Night => CloudMood.Night,
        SkyKind.Storm => CloudMood.Storm,
        SkyKind.Rain => CloudMood.Rain,
        SkyKind.Snow => CloudMood.Snow,
        SkyKind.Cave => CloudMood.Sleepy,
        _ => CloudMood.Day
    };

    internal static Texture2D Of(SkyKind sky)
    {
        int key = (int)sky * 4 + (int)Game1.season;
        if (!Painted.TryGetValue(key, out Texture2D? texture) || texture.IsDisposed)
            Painted[key] = texture = Paint(sky, Game1.season);
        return texture;
    }

    internal static Rectangle Frame(double now) => new((int)(now / 130) % Frames * Size, 0, Size, Size);

    internal static void Forget()
    {
        foreach (Texture2D texture in Painted.Values)
            texture.Dispose();
        Painted.Clear();
    }

    // ------------------------------------------------------------------ painting
    private static (Color Top, Color Middle, Color Low) Tones(SkyKind sky) => sky switch
    {
        SkyKind.Dawn => (new(122, 146, 214), new(238, 178, 188), new(255, 224, 170)),
        SkyKind.Day => (new(88, 158, 230), new(146, 206, 247), new(214, 242, 252)),
        SkyKind.Sunset => (new(92, 78, 156), new(230, 118, 108), new(255, 200, 112)),
        SkyKind.Night => (new(20, 24, 70), new(40, 50, 116), new(78, 90, 166)),
        SkyKind.Rain => (new(80, 98, 130), new(120, 140, 170), new(164, 182, 202)),
        SkyKind.Storm => (new(44, 46, 76), new(74, 76, 112), new(112, 112, 146)),
        SkyKind.Snow => (new(146, 178, 212), new(196, 218, 238), new(236, 245, 252)),
        SkyKind.Cave => (new(30, 24, 42), new(52, 40, 60), new(92, 64, 66)),
        _ => (new(150, 98, 66), new(188, 130, 88), new(222, 172, 118))
    };

    private static (Color Far, Color Near) Hills(SkyKind sky, Season season)
    {
        (Color far, Color near) = season switch
        {
            Season.Summer => (new Color(96, 176, 116), new Color(58, 140, 74)),
            Season.Fall => (new Color(222, 150, 84), new Color(186, 98, 56)),
            Season.Winter => (new Color(214, 230, 244), new Color(172, 198, 226)),
            _ => (new Color(142, 206, 118), new Color(92, 172, 88))
        };
        Color veil = Tones(sky).Middle;
        float hide = sky switch { SkyKind.Night => 0.74f, SkyKind.Storm => 0.66f, SkyKind.Rain => 0.46f, SkyKind.Sunset => 0.42f, SkyKind.Dawn => 0.3f, SkyKind.Snow => 0.2f, _ => 0.08f };
        if (sky is SkyKind.Night or SkyKind.Storm)
            veil = Tones(sky).Top;
        return (Color.Lerp(far, veil, hide), Color.Lerp(near, veil, hide));
    }

    private static Texture2D Paint(SkyKind sky, Season season)
    {
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, Size * Frames, Size);
        var pixels = new Color[Size * Frames * Size];
        (Color top, Color middle, Color low) = Tones(sky);
        (Color far, Color near) = Hills(sky, season);
        bool open = sky is not (SkyKind.Cave or SkyKind.Home);
        float c = Size / 2f;

        for (int f = 0; f < Frames; f++)
        {
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float dx = x + 0.5f - c, dy = y + 0.5f - c;
                    if (dx * dx + dy * dy > Radius * Radius)
                        continue;

                    // nine flat tones with a checkered edge between them
                    float t = Math.Clamp((y - 2f) / (Size - 16f), 0f, 1f) * 9f;
                    int band = (int)t;
                    if (t - band > (Checker[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f)
                        band++;
                    float level = band / 9f;
                    Color tone = level < 0.5f ? Color.Lerp(top, middle, level * 2f) : Color.Lerp(middle, low, level * 2f - 1f);
                    if (sky == SkyKind.Home && (x / 6 & 1) == 0)
                        tone = Color.Lerp(tone, new Color(255, 220, 160), 0.13f);
                    if (open)
                    {
                        float farHill = Size * 0.67f - MathF.Sin(x * 0.085f + 0.6f) * 5f - MathF.Sin(x * 0.19f) * 1.6f;
                        float nearHill = Size * 0.79f - MathF.Sin(x * 0.07f + 2.6f) * 5f - MathF.Sin(x * 0.23f + 1f) * 1.2f;
                        if (y > nearHill)
                            tone = y - nearHill < 1.5f ? Color.Lerp(near, Color.White, 0.22f) : near;
                        else if (y > farHill)
                            tone = y - farHill < 1.5f ? Color.Lerp(far, Color.White, 0.24f) : far;
                    }
                    pixels[y * Size * Frames + f * Size + x] = tone;
                }
            }
            Details(pixels, f, sky);
        }

        texture.SetData(pixels);
        return texture;
    }

    private static void Details(Color[] pixels, int f, SkyKind sky)
    {
        void Dot(int x, int y, Color tone, float strength = 1f)
        {
            float c = Size / 2f, dx = x + 0.5f - c, dy = y + 0.5f - c;
            if (x < 0 || y < 0 || x >= Size || y >= Size || dx * dx + dy * dy > Radius * Radius)
                return;
            int at = y * Size * Frames + f * Size + x;
            pixels[at] = Color.Lerp(pixels[at], tone, strength);
        }

        void Ball(float cx, float cy, float r, Color core, Color rim)
        {
            for (int y = (int)(cy - r) - 1; y <= cy + r + 1; y++)
            {
                for (int x = (int)(cx - r) - 1; x <= cx + r + 1; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy);
                    if (d < r)
                        Dot(x, y, d > r - 1.2f ? rim : core);
                }
            }
        }

        void Far(float cx, float cy, float scale, Color tone, float strength)
        {
            foreach ((float px, float py, float r) in new[] { (-7f, 1f, 3.4f), (-2f, -1.5f, 4.6f), (4f, 0f, 4f), (9f, 1.6f, 2.8f) })
            {
                for (int y = (int)(cy + (py - r) * scale); y <= cy + 3f * scale; y++)
                {
                    for (int x = (int)(cx + (px - r) * scale); x <= cx + (px + r) * scale; x++)
                    {
                        float dx = (x + 0.5f - cx) / scale - px, dy = (y + 0.5f - cy) / scale - py;
                        if (dx * dx + dy * dy < r * r)
                            Dot(x, y, tone, strength);
                    }
                }
            }
        }

        switch (sky)
        {
            case SkyKind.Day:
                Ball(64f, 17f, 6.5f, new Color(255, 244, 176), new Color(255, 218, 116));
                Far(14f, 24f, 1f, Color.White, 0.85f);
                Far(50f, 10f, 0.7f, Color.White, 0.7f);
                break;
            case SkyKind.Dawn:
                Ball(16f, 45f, 8f, new Color(255, 238, 190), new Color(255, 206, 146));
                Far(60f, 20f, 0.9f, new Color(255, 232, 226), 0.75f);
                break;
            case SkyKind.Sunset:
                Ball(63f, 45f, 9f, new Color(255, 236, 160), new Color(255, 184, 96));
                Far(16f, 26f, 1f, new Color(255, 176, 142), 0.7f);
                Far(52f, 14f, 0.7f, new Color(206, 116, 146), 0.6f);
                break;
            case SkyKind.Night:
                Ball(63f, 18f, 6f, new Color(255, 246, 208), new Color(232, 212, 150));
                Ball(66.4f, 16f, 5f, new Color(30, 38, 92), new Color(30, 38, 92));
                for (int i = 0; i < 26; i++)
                {
                    int x = (i * 37 + 11) % Size, y = (i * 23 + 7) % 48;
                    float blink = 0.5f + 0.5f * MathF.Sin(f / (float)Frames * MathF.Tau + i * 1.9f);
                    Dot(x, y, new Color(255, 246, 214), 0.35f + 0.65f * blink);
                    if (i % 6 == 0 && blink > 0.72f)
                    {
                        Dot(x - 1, y, Color.White, 0.5f);
                        Dot(x + 1, y, Color.White, 0.5f);
                        Dot(x, y - 1, Color.White, 0.5f);
                        Dot(x, y + 1, Color.White, 0.5f);
                    }
                }
                break;
            case SkyKind.Rain:
            case SkyKind.Storm:
                Far(16f, 16f, 1.3f, sky == SkyKind.Storm ? new Color(62, 62, 92) : new Color(150, 166, 190), 0.9f);
                Far(58f, 13f, 1.4f, sky == SkyKind.Storm ? new Color(56, 56, 84) : new Color(140, 158, 184), 0.9f);
                for (int i = 0; i < 34; i++)
                {
                    int x = (i * 29 + 5) % Size, y = ((i * 17 + 3) % 40 + f * 5) % 40 + (i % 2) * 40;
                    for (int k = 0; k < 4; k++)
                        Dot(x - k / 2, y + k, new Color(206, 226, 246), 0.55f);
                }
                if (sky == SkyKind.Storm && f is 2 or 4)
                {
                    int[] bolt = { 0, 0, -1, -2, -2, 1, 1, 0, -1, -2, -3 };
                    for (int k = 0; k < bolt.Length * 2; k++)
                    {
                        Dot(15 + bolt[k / 2], 24 + k, new Color(255, 246, 190));
                        Dot(16 + bolt[k / 2], 24 + k, new Color(255, 224, 110));
                    }
                }
                break;
            case SkyKind.Snow:
                for (int i = 0; i < 30; i++)
                {
                    int y = ((i * 19 + 5) % 80 + f * 10) % 80, x = (i * 31 + 9) % Size + (int)MathF.Round(MathF.Sin(y * 0.16f + i) * 2f);
                    Dot(x, y, Color.White);
                    if (i % 3 == 0)
                        Dot(x + 1, y, Color.White, 0.7f);
                }
                break;
            case SkyKind.Cave:
                for (int i = 0; i < 12; i++)
                {
                    int x = (i * 41 + 6) % Size, length = 6 + i * 7 % 9;
                    for (int k = 0; k < length; k++)
                    {
                        for (int s = -(length - k) / 4; s <= (length - k) / 4; s++)
                            Dot(x + s, k + 2, new Color(24, 18, 34));
                    }
                }
                for (int i = 0; i < 13; i++)
                {
                    float blink = 0.5f + 0.5f * MathF.Sin(f / (float)Frames * MathF.Tau + i * 2.3f);
                    Color gem = (i % 3) switch { 0 => new Color(120, 226, 236), 1 => new Color(222, 146, 246), _ => new Color(250, 214, 122) };
                    Dot((i * 53 + 8) % Size, (i * 31 + 20) % 54 + 12, gem, 0.3f + 0.7f * blink);
                }
                break;
            case SkyKind.Home:
                float glow = 0.5f + 0.5f * MathF.Sin(f / (float)Frames * MathF.Tau);
                for (int y = 0; y < 40; y++)
                {
                    for (int x = 0; x < Size; x++)
                    {
                        float d = MathF.Sqrt((x - 62f) * (x - 62f) + (y - 16f) * (y - 16f));
                        if (d < 20f + glow)
                            Dot(x, y, new Color(255, 232, 166), 0.5f * (1f - d / (20f + glow)));
                    }
                }
                Ball(62f, 16f, 3.6f, new Color(255, 250, 220), new Color(255, 226, 140));
                break;
        }
    }
}
