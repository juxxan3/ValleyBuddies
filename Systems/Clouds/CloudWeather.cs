using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>What falls from a cloud, rises from it or looks over it. Everything follows the clock: nothing to store, nothing to clean.</summary>
internal static class CloudWeather
{
    private const int P = CloudSheet.Pixel;

    /// <summary>A repeatable number between 0 and 1.</summary>
    private static float Dice(int n)
    {
        unchecked
        {
            uint h = (uint)n * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0xFFFF) / 65535f;
        }
    }

    private static float Loop(double now, float period, float offset)
    {
        float t = (float)(now / period % 1.0) + offset;
        return t - MathF.Floor(t);
    }

    // ------------------------------------------------------------------ behind the cloud
    internal static void Behind(SpriteBatch b, CloudMood mood, Rectangle inner, float grown, float strength, double now)
    {
        if (grown <= 0.35f)
            return;
        float rise = (grown - 0.35f) / 0.65f;
        rise = 1f - (1f - rise) * (1f - rise);
        Color white = Color.White * strength;
        switch (mood)
        {
            case CloudMood.Sunny:
                CloudBits.Draw(b, (int)(now / 420) % 2 == 0 ? CloudBit.SunA : CloudBit.SunB, new Vector2(inner.Right - 6f, inner.Top + 14f - 32f * rise + MathF.Sin((float)now * 0.0015f) * 2f), white);
                break;
            case CloudMood.Night:
                CloudBits.Draw(b, CloudBit.Moon, new Vector2(inner.Left + 8f, inner.Top + 14f - 56f * rise + MathF.Sin((float)now * 0.0012f) * 2f), white);
                break;
            case CloudMood.Shiny:
                CloudBits.Draw(b, CloudBit.Rainbow, new Vector2(inner.Center.X, inner.Top + 12f - 26f * rise), white * 0.9f);
                break;
        }
    }

    // ------------------------------------------------------------------ in front of it
    internal static void InFront(SpriteBatch b, CloudMood mood, Rectangle inner, float grown, float strength, double now, int seed)
    {
        if (grown < 0.9f)
            return;
        switch (mood)
        {
            case CloudMood.Love:
                for (int i = 0; i < 4; i++)
                {
                    float t = Loop(now, 2600f, i * 0.25f + Dice(seed + i) * 0.1f);
                    var at = new Vector2(inner.X + inner.Width * (0.08f + 0.28f * i) + MathF.Sin(t * 7f + i) * 7f, inner.Top - 18f - t * 40f);
                    CloudBits.Draw(b, i % 2 == 0 ? CloudBit.Heart : CloudBit.HeartSmall, at, Color.White * (strength * MathF.Sin(t * MathF.PI)));
                }
                break;

            case CloudMood.Rain:
            case CloudMood.Sad:
            case CloudMood.Storm:
                int drops = Math.Clamp(inner.Width / (mood == CloudMood.Sad ? 44 : 26), 3, 9);
                for (int i = 0; i < drops; i++)
                {
                    float t = Loop(now, mood == CloudMood.Sad ? 1500f : 860f, Dice(seed * 7 + i));
                    var at = new Vector2(inner.X + (i + 0.5f) / drops * inner.Width + (Dice(seed + i * 3) - 0.5f) * 14f, inner.Bottom + 22f + t * t * 34f);
                    CloudBits.Draw(b, CloudBit.Drop, at, Color.White * (strength * 0.92f * (1f - t * t)), 3f);
                }
                float flash = mood == CloudMood.Storm ? Flash(now, seed) : 0f;
                if (flash > 0.25f)
                    CloudBits.Draw(b, CloudBit.Bolt, new Vector2(inner.X + inner.Width * (0.25f + 0.5f * Dice((int)(now / 1900) + seed)), inner.Bottom + 34f), Color.White * strength);
                break;

            case CloudMood.Snow:
                int flakes = Math.Clamp(inner.Width / 34, 3, 7);
                for (int i = 0; i < flakes; i++)
                {
                    float t = Loop(now, 2700f, Dice(seed * 5 + i));
                    var at = new Vector2(inner.X + (i + 0.5f) / flakes * inner.Width + MathF.Sin(t * 6f + i * 2f) * 8f, inner.Bottom + 18f + t * 40f);
                    CloudBits.Draw(b, i % 3 == 0 ? CloudBit.Flake : CloudBit.FlakeSmall, at, Color.White * (strength * (1f - t)), 3f, t * 2f);
                }
                break;

            case CloudMood.Night:
                for (int i = 0; i < 6; i++)
                {
                    float blink = 0.5f + 0.5f * MathF.Sin((float)now * (0.0021f + 0.0007f * (i % 3)) + i * 2.1f);
                    CloudBits.Draw(b, i % 3 == 0 ? CloudBit.Star : CloudBit.Dot, Edge(inner, i, seed), Color.White * (strength * blink), 3f);
                }
                break;

            case CloudMood.Shiny:
                for (int i = 0; i < 5; i++)
                {
                    float blink = MathF.Max(0f, MathF.Sin((float)now * 0.0034f + i * 1.7f));
                    CloudBits.Draw(b, i % 2 == 0 ? CloudBit.Sparkle : CloudBit.Star, Edge(inner, i, seed + 3), Color.White * (strength * blink), i % 2 == 0 ? 3f : P);
                }
                break;

            case CloudMood.Music:
                for (int i = 0; i < 3; i++)
                {
                    float t = Loop(now, 2300f, i / 3f);
                    var at = new Vector2(inner.X + inner.Width * (0.16f + 0.34f * i) + MathF.Sin(t * 9f + i) * 9f, inner.Top - 16f - t * 38f);
                    CloudBits.Draw(b, i == 1 ? CloudBit.NotePair : CloudBit.Note, at, Color.White * (strength * MathF.Sin(t * MathF.PI)), P, MathF.Sin(t * 9f + i) * 0.18f);
                }
                break;

            case CloudMood.Sleepy:
                for (int i = 0; i < 3; i++)
                {
                    float t = Loop(now, 3000f, i / 3f);
                    CloudBits.Draw(b, i == 0 ? CloudBit.ZSmall : CloudBit.Z, new Vector2(inner.Right - 14f + t * 26f + MathF.Sin(t * 6f) * 5f, inner.Top - 8f - t * 44f), Color.White * (strength * MathF.Sin(t * MathF.PI)), 3f + t);
                }
                break;

            case CloudMood.Yummy:
                for (int i = 0; i < 3; i++)
                {
                    float t = Loop(now, 2100f, i * 0.37f);
                    CloudBits.Draw(b, (int)(now / 260 + i) % 2 == 0 ? CloudBit.SteamA : CloudBit.SteamB, new Vector2(inner.X + inner.Width * (0.28f + 0.22f * i), inner.Top - 22f - t * 30f), Color.White * (strength * 0.75f * MathF.Sin(t * MathF.PI)));
                }
                break;

            case CloudMood.Breeze:
                for (int i = 0; i < 3; i++)
                {
                    float t = Loop(now, 3400f, i / 3f);
                    var at = new Vector2(inner.Left - 44f + t * (inner.Width + 88f), inner.Bottom + 10f - i * 26f + MathF.Sin(t * 11f + i) * 9f);
                    CloudBits.Draw(b, Game1.season == Season.Spring ? CloudBit.Petal : CloudBit.Leaf, at, Color.White * (strength * MathF.Sin(t * MathF.PI)), P, t * 6f + i);
                }
                break;
        }
    }

    /// <summary>A place on the rim of the cloud, where stars and sparkles do not cover the words.</summary>
    private static Vector2 Edge(Rectangle inner, int i, int seed)
    {
        float along = Dice(seed * 11 + i * 5), off = 6f + Dice(seed + i * 17) * 14f;
        return (i % 4) switch
        {
            0 => new Vector2(inner.X + inner.Width * along, inner.Top - off),
            1 => new Vector2(inner.Right + off, inner.Y + inner.Height * along),
            2 => new Vector2(inner.X + inner.Width * (1f - along), inner.Bottom + off),
            _ => new Vector2(inner.Left - off, inner.Y + inner.Height * (1f - along))
        };
    }

    /// <summary>The little bolt under an angry cloud. The cloud itself never lights up: in a full room that was a lot of flashes.</summary>
    internal static float Flash(double now, int seed)
    {
        float t = Loop(now, 1900f, Dice(seed));
        return t < 0.13f ? 1f : 0f;
    }

    /// <summary>A touched cloud: its weather flies off in a ring.</summary>
    internal static void Burst(SpriteBatch b, CloudMood mood, Rectangle inner, float gone, float strength)
    {
        CloudBit bit = mood switch
        {
            CloudMood.Love => CloudBit.Heart,
            CloudMood.Snow => CloudBit.Flake,
            CloudMood.Music => CloudBit.Note,
            CloudMood.Night or CloudMood.Shiny or CloudMood.Sunny or CloudMood.Yummy => CloudBit.Sparkle,
            CloudMood.Breeze => CloudBit.Leaf,
            CloudMood.Sleepy => CloudBit.Z,
            _ => CloudBit.Drop
        };
        var center = new Vector2(inner.Center.X, inner.Center.Y);
        float reach = 1f - (1f - gone) * (1f - gone);
        for (int i = 0; i < 12; i++)
        {
            float turn = i / 12f * MathF.Tau + Dice(i) * 0.4f;
            var at = center + new Vector2(MathF.Cos(turn) * (inner.Width / 2f + 10f + 46f * reach), MathF.Sin(turn) * (inner.Height / 2f + 10f + 40f * reach) + gone * gone * 26f);
            CloudBits.Draw(b, bit, at, Color.White * (strength * (1f - gone)), 3f + Dice(i * 3) * 1.4f, turn + gone * 2f);
        }
    }
}
