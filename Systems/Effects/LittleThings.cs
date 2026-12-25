using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace ValleyBuddies.Systems.Effects;

internal enum Little
{
    Firefly, Bubble, Note, Confetti, Ribbon, Snowball, SnowBurst, Stone, Splash, Puff, Seed, Beetle, Meteor, Heart, Ember, Snowman,

    // these are the game's own
    Sparkle, Petal, GreenLeaf, AutumnLeaf, Butterfly, Ring, Star
}

/// <summary>
/// The little things that float, fall and splash around two friends. Every small effect of the mod asks for them here, so
/// each one shows the picture it means, and in a farm with more players everybody sees it.
/// </summary>
internal static class LittleThings
{
    internal const string TextureName = "Mods/juxxan.valleybuddies/Little";
    private const string Cursors = "LooseSprites\\Cursors";

    private readonly record struct Look(string Texture, Rectangle First, int Pictures, float Pace);

    private static readonly Dictionary<Little, Look> Looks = new()
    {
        [Little.Firefly] = new(TextureName, new Rectangle(0, 0, 16, 16), 8, 115f),
        [Little.Bubble] = new(TextureName, new Rectangle(0, 16, 16, 16), 8, 190f),
        [Little.Note] = new(TextureName, new Rectangle(0, 32, 16, 16), 1, 1700f),
        [Little.Confetti] = new(TextureName, new Rectangle(0, 48, 8, 8), 8, 62f),
        [Little.Ribbon] = new(TextureName, new Rectangle(64, 48, 8, 8), 8, 70f),
        [Little.Snowball] = new(TextureName, new Rectangle(0, 64, 16, 16), 4, 70f),
        [Little.SnowBurst] = new(TextureName, new Rectangle(64, 64, 16, 16), 4, 85f),
        [Little.Stone] = new(TextureName, new Rectangle(0, 80, 16, 16), 4, 55f),
        [Little.Splash] = new(TextureName, new Rectangle(64, 80, 16, 16), 4, 90f),
        [Little.Puff] = new(TextureName, new Rectangle(0, 96, 16, 16), 8, 120f),
        [Little.Seed] = new(TextureName, new Rectangle(0, 112, 16, 16), 4, 210f),
        [Little.Beetle] = new(TextureName, new Rectangle(0, 128, 16, 16), 4, 70f),
        [Little.Meteor] = new(TextureName, new Rectangle(0, 144, 32, 32), 4, 60f),
        [Little.Heart] = new(TextureName, new Rectangle(0, 176, 16, 16), 4, 170f),
        [Little.Ember] = new(TextureName, new Rectangle(64, 176, 16, 16), 4, 260f),
        [Little.Snowman] = new(TextureName, new Rectangle(0, 192, 24, 32), 1, 9000f),

        [Little.Sparkle] = new("LooseSprites\\Cursors_1_6", new Rectangle(304, 397, 11, 11), 12, 62f),
        [Little.Petal] = new(Cursors, new Rectangle(352, 1184, 16, 16), 11, 78f),
        [Little.GreenLeaf] = new(Cursors, new Rectangle(352, 1200, 16, 16), 11, 78f),
        [Little.AutumnLeaf] = new(Cursors, new Rectangle(352, 1216, 16, 16), 11, 78f),
        [Little.Butterfly] = new("TileSheets\\critters", new Rectangle(128, 96, 16, 16), 4, 80f),
        [Little.Ring] = new("TileSheets\\animations", new Rectangle(0, 0, 64, 64), 8, 85f),
        [Little.Star] = new(Cursors, new Rectangle(346, 400, 8, 8), 1, 900f)
    };

    internal static void Register(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += static (_, e) =>
        {
            if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
                e.LoadFrom(LittleArt.Paint, AssetLoadPriority.Exclusive);
        };
    }

    /// <summary>
    /// One of them, by its center. The fade is what it loses in each tick, the spin what it turns in each tick, and the sway
    /// how far it drifts to both sides while it goes.
    /// </summary>
    internal static TemporaryAnimatedSprite Make(Little kind, Vector2 center, Color? tint = null, float scale = 4f, int loops = 1, int delay = 0, Vector2? motion = null, Vector2? pull = null,
        float fade = 0f, float spin = 0f, float turn = 0f, int variant = 0, float pace = 0f, float depth = 1f, float growth = 0f, bool flipped = false)
    {
        Look look = Looks[kind];
        Rectangle first = look.First;
        first.X += variant * first.Width * look.Pictures;
        return new TemporaryAnimatedSprite(look.Texture, first, pace > 0f ? pace : look.Pace, look.Pictures, loops, center - new Vector2(first.Width, first.Height) * scale / 2f, false, flipped, depth, fade, tint ?? Color.White, scale, growth, turn, spin)
        {
            delayBeforeAnimationStart = delay,
            motion = motion ?? Vector2.Zero,
            acceleration = pull ?? Vector2.Zero,
            pingPong = kind == Little.Butterfly
        };
    }

    /// <summary>The same thing, drifting from side to side as it goes up or down.</summary>
    internal static TemporaryAnimatedSprite Sway(TemporaryAnimatedSprite thing, float range, float loopMs)
    {
        thing.xPeriodic = true;
        thing.xPeriodicRange = range;
        thing.xPeriodicLoopTime = loopMs;
        return thing;
    }

    /// <summary>Where they go instead of a map, while a scene that hides the map asks for them. It has to keep them moving and draw them.</summary>
    internal static List<TemporaryAnimatedSprite>? Stage { get; set; }

    /// <summary>Lets them go in a place. The others only get pictures their game knows.</summary>
    internal static void Let(GameLocation? place, params TemporaryAnimatedSprite[] things)
    {
        if (Stage != null)
        {
            Stage.AddRange(things);
            return;
        }
        if (place == null || things.Length == 0)
            return;
        if (Context.IsMultiplayer && TogetherPost.EverybodyHasThisMod)
        {
            Game1.Multiplayer.broadcastSprites(place, things);
            return;
        }
        foreach (TemporaryAnimatedSprite thing in things)
            place.temporarySprites.Add(thing);
    }

    private static float Any(float from, float to) => from + (float)Game1.random.NextDouble() * (to - from);
    private static Vector2 Near(Vector2 center, float x, float y) => center + new Vector2(Any(-x, x), Any(-y, y));

    // ------------------------------------------------------------------ small scenes with them
    /// <summary>Fireflies that light up and go out, each at its own pace, wandering around a point.</summary>
    internal static void Fireflies(GameLocation place, Vector2 center, int count)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
        {
            var one = Sway(Make(Little.Firefly, Near(center, 150f, 96f), scale: Any(2.6f, 4f) > 3.3f ? 4f : 3f, loops: Game1.random.Next(4, 8), delay: Game1.random.Next(0, 1500), pace: Any(95f, 150f)), Any(18f, 58f), Any(2600f, 5200f));
            one.yPeriodic = true;
            one.yPeriodicRange = Any(12f, 34f);
            one.yPeriodicLoopTime = Any(1900f, 3700f);
            one.lightId = $"juxxan.valleybuddies_Firefly_{Game1.random.Next()}";
            one.lightRadius = Any(0.5f, 0.8f);
            one.lightcolor = new Color(92, 26, 118);
            all[i] = one;
        }
        Let(place, all);
    }

    /// <summary>Petals, or leaves of the season, that come down turning.</summary>
    internal static void Shower(GameLocation place, Vector2 center, Little kind, int count, float reach = 110f)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
        {
            float fall = Any(0.8f, 1.5f);
            all[i] = Sway(Make(kind, center + new Vector2(Any(-reach, reach), Any(-170f, -70f)), scale: Any(0f, 1f) < 0.35f ? 3f : 4f, loops: 3, delay: i * 85, motion: new Vector2(0f, fall), fade: 0.0045f, pace: Any(62f, 96f), flipped: i % 2 == 0), Any(14f, 34f), Any(1300f, 2300f));
        }
        Let(place, all);
    }

    /// <summary>A heap of leaves thrown to the air.</summary>
    internal static void LeafBurst(GameLocation place, Vector2 center, int count)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
        {
            float way = Any(-MathF.PI * 0.92f, -MathF.PI * 0.08f), push = Any(2.4f, 5f);
            all[i] = Make(i % 5 == 0 ? Little.GreenLeaf : Little.AutumnLeaf, Near(center, 22f, 8f), loops: 2, motion: new Vector2(MathF.Cos(way) * push, MathF.Sin(way) * push), pull: new Vector2(0f, 0.09f), fade: 0.008f, pace: Any(52f, 84f), flipped: i % 2 == 0);
        }
        Let(place, all);
    }

    private static readonly Color[] Party = { new(255, 98, 146), new(255, 206, 84), new(90, 190, 255), new(122, 222, 110), new(255, 142, 72), new(186, 130, 255) };

    /// <summary>Paper confetti and curled ribbons, shot up, that come down fluttering.</summary>
    internal static void Confetti(GameLocation place, Vector2 center, int count)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
        {
            float way = Any(-MathF.PI * 0.86f, -MathF.PI * 0.14f), push = Any(3.2f, 6.4f);
            all[i] = Make(i % 4 == 3 ? Little.Ribbon : Little.Confetti, Near(center, 14f, 8f), Party[i % Party.Length], loops: 5, delay: i % 3 * 60, motion: new Vector2(MathF.Cos(way) * push * 0.8f, MathF.Sin(way) * push), pull: new Vector2(0f, 0.1f), fade: 0.007f, pace: Any(46f, 80f));
        }
        Let(place, all);
    }

    internal static void Bubbles(GameLocation place, Vector2 center, int count)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
            all[i] = Sway(Make(Little.Bubble, Near(center, 34f, 14f), scale: Any(0f, 1f) < 0.45f ? 2f : 3f, delay: i * 150, motion: new Vector2(0f, Any(-1.1f, -0.6f)), pace: Any(150f, 230f)), Any(8f, 20f), Any(1300f, 2100f));
        Let(place, all);
    }

    internal static void Hearts(GameLocation place, Vector2 center, int count)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
            all[i] = Sway(Make(Little.Heart, Near(center, 26f, 10f), scale: i % 3 == 0 ? 3f : 2f, loops: 3, delay: i * 190, motion: new Vector2(0f, Any(-1f, -0.6f)), fade: 0.007f), Any(6f, 14f), Any(1200f, 1900f));
        Let(place, all);
    }

    internal static void Sparkles(GameLocation place, Vector2 center, int count, Color tint, float reach = 40f)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
            all[i] = Make(Little.Sparkle, Near(center, reach, reach * 0.8f), tint, scale: i % 3 == 0 ? 4f : 3f, delay: i * 70, motion: new Vector2(0f, -0.3f), pace: Any(48f, 78f));
        Let(place, all);
    }

    internal static void Embers(GameLocation place, Vector2 center, int count)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
            all[i] = Sway(Make(Little.Ember, Near(center, 30f, 12f), scale: 3f, delay: i * 110, motion: new Vector2(0f, Any(-1.7f, -0.9f)), pace: Any(230f, 380f)), Any(6f, 18f), Any(900f, 1700f));
        Let(place, all);
    }

    /// <summary>Smoke, steam, dust or breath, by its color. It widens as it goes up.</summary>
    internal static void Puffs(GameLocation place, Vector2 center, Color tint, int count = 2, float scale = 3f, float rise = 0.6f, float drift = 0.15f)
    {
        var all = new TemporaryAnimatedSprite[count];
        for (int i = 0; i < count; i++)
            all[i] = Make(Little.Puff, Near(center, count > 1 ? 9f : 0f, 5f), tint * (1f - i * 0.12f), scale: scale, delay: i * 170, motion: new Vector2(Any(-drift, drift), -rise * Any(0.8f, 1.2f)), pace: Any(100f, 145f), flipped: i % 2 == 1);
        Let(place, all);
    }

    internal static void Notes(GameLocation place, Vector2 center, int which, Color tint)
    {
        Let(place, Sway(Make(Little.Note, center, tint, scale: 3f, motion: new Vector2(0f, -0.9f), fade: 0.009f, variant: Math.Abs(which) % 4), 9f, 1100f));
    }

    /// <summary>Something thrown from a point to another: it goes up and comes down by itself in this many ticks.</summary>
    internal static void Throw(GameLocation place, Little kind, Vector2 from, Vector2 to, int ticks, float height, float scale)
    {
        float pull = 8f * height / (ticks * (float)ticks), up = (to.Y - from.Y - pull * ticks * (ticks - 1) / 2f) / ticks;
        Look look = Looks[kind];
        int loops = Math.Max(1, (int)MathF.Ceiling(ticks * 16.7f / (look.Pace * look.Pictures)));
        float pace = ticks * 16.7f / (loops * look.Pictures);
        Let(place, Make(kind, from, scale: scale, loops: loops, motion: new Vector2((to.X - from.X) / ticks, up), pull: new Vector2(0f, pull), pace: pace));
    }

    /// <summary>Something of the game thrown in the same way, spinning, with a few sparks behind it.</summary>
    internal static void Toss(GameLocation place, string texture, Rectangle source, Vector2 from, Vector2 to, int ticks, float height, float scale, Color trail)
    {
        float pull = 8f * height / (ticks * (float)ticks), up = (to.Y - from.Y - pull * ticks * (ticks - 1) / 2f) / ticks;
        int sparks = Math.Clamp(ticks / 4, 2, 5);
        var all = new TemporaryAnimatedSprite[sparks + 1];
        for (int i = 0; i < sparks; i++)
        {
            float tick = ticks * (i + 0.6f) / (sparks + 0.4f);
            var at = new Vector2(from.X + (to.X - from.X) * tick / ticks, from.Y + up * tick + pull * tick * (tick - 1f) / 2f);
            all[i] = Make(Little.Sparkle, at, trail, scale: 2.4f, delay: (int)(tick * 16.7f), pace: 32f);
        }
        bool toLeft = to.X < from.X;
        all[sparks] = new TemporaryAnimatedSprite(texture, source, ticks * 16.7f, 1, 1, from - new Vector2(source.Width, source.Height) * scale / 2f, false, toLeft, 1f, 0f, Color.White, scale, 0f, 0f, toLeft ? -0.3f : 0.3f)
        {
            motion = new Vector2((to.X - from.X) / ticks, up),
            acceleration = new Vector2(0f, pull)
        };
        Let(place, all);
    }

    internal static void SnowBurst(GameLocation place, Vector2 at)
    {
        var all = new TemporaryAnimatedSprite[7];
        all[0] = Make(Little.SnowBurst, at, scale: 5f, pace: 75f);
        for (int i = 1; i < all.Length; i++)
        {
            float way = i * MathF.Tau / 6f;
            all[i] = Make(Little.Snowball, at, scale: i % 2 == 0 ? 1f : 1.5f, loops: 2, motion: new Vector2(MathF.Cos(way) * 2.3f, MathF.Sin(way) * 1.6f - 1.6f), pull: new Vector2(0f, 0.16f), fade: 0.02f);
        }
        Let(place, all);
    }

    /// <summary>A stone, or a drop, touches the water.</summary>
    internal static void Splash(GameLocation place, Vector2 at, float scale = 4f)
    {
        float depth = Math.Clamp((at.Y + 6f) / 10000f, 0.001f, 0.99f);
        Let(place, Make(Little.Ring, at, scale: scale / 4f, depth: Math.Max(0.0001f, depth - 0.003f)), Make(Little.Splash, at - new Vector2(0f, 6f * scale), scale: scale, depth: depth));
    }
}
