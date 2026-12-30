namespace ValleyBuddies.Systems.LivingEvents;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Effects;

/// <summary>
/// Ephemeral visual FX and safe audio engine for living micro-events, seasonal actions,
/// birthday confetti, and musical melodies. Uses only TemporaryAnimatedSprites (0 save corruption).
/// </summary>
public static class LivingVisualFxService
{
    private sealed class ScheduledFxAction
    {
        public ulong RunAtTick { get; set; }
        public Action Callback { get; set; } = static () => { };
    }

    private sealed class FlyingProjectileTask
    {
        public string LocationName { get; set; } = string.Empty;
        public ulong StartTick { get; set; }
        public ulong DurationTicks { get; set; }
        public Action<GameLocation>? OnImpact { get; set; }
    }

    private static readonly List<ScheduledFxAction> _scheduled = new();
    private static readonly List<FlyingProjectileTask> _projectiles = new();

    public static void Reset()
    {
        _scheduled.Clear();
        _projectiles.Clear();
    }

    public static void ScheduleAfterTicks(int delayTicks, Action callback)
    {
        if (callback == null) return;
        ulong target = ModEntry.CurrentTick + (ulong)Math.Max(1, delayTicks);
        _scheduled.Add(new ScheduledFxAction { RunAtTick = target, Callback = callback });
    }

    public static void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady) return;

        for (int i = _scheduled.Count - 1; i >= 0; i--)
        {
            if (gameTick >= _scheduled[i].RunAtTick)
            {
                var cb = _scheduled[i].Callback;
                _scheduled.RemoveAt(i);
                try { cb(); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            }
        }

        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var proj = _projectiles[i];
            if (gameTick >= proj.StartTick + proj.DurationTicks)
            {
                _projectiles.RemoveAt(i);
                var loc = Game1.getLocationFromName(proj.LocationName);
                if (loc != null)
                {
                    try { proj.OnImpact?.Invoke(loc); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                }
            }
        }
    }

    public static bool PlaySafeSound(GameLocation? loc, string cueName)
    {
        if (loc == null || string.IsNullOrWhiteSpace(cueName)) return false;
        try
        {
            if (Game1.soundBank != null && !Game1.soundBank.Exists(cueName))
                return false;
            loc.playSound(cueName);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool PlayPitchedNoteCue(GameLocation? loc, string cueName, int pitchValue)
    {
        if (loc == null || string.IsNullOrWhiteSpace(cueName)) return false;
        try
        {
            if (Game1.soundBank == null || !Game1.soundBank.Exists(cueName))
                return false;

            if (Game1.currentLocation == null || Game1.currentLocation == loc)
            {
                var cue = Game1.soundBank.GetCue(cueName);
                cue.SetVariable("Pitch", pitchValue);
                cue.Play();
                return true;
            }
            return false;
        }
        catch
        {
            return PlaySafeSound(loc, cueName);
        }
    }

    public static void LaunchParabolicSnowball(GameLocation? loc, Vector2 fromStandingPixel, Vector2 toStandingPixel, Character? impactTarget, bool spawnHeartLaugh = false)
    {
        if (loc == null) return;
        Vector2 start = fromStandingPixel + new Vector2(0f, -44f);
        Vector2 end = toStandingPixel + new Vector2(0f, -36f);

        PlaySafeSound(loc, "throw");
        LittleThings.Throw(loc, Little.Snowball, start, end, ticks: 28, height: 56f, scale: 3f);

        _projectiles.Add(new FlyingProjectileTask
        {
            LocationName = loc.NameOrUniqueName,
            StartTick = ModEntry.CurrentTick,
            DurationTicks = 28,
            OnImpact = hitLoc =>
            {
                SpawnSnowballExplosion(hitLoc, end);
                if (!PlaySafeSound(hitLoc, "snowyStep"))
                    PlaySafeSound(hitLoc, "thudStep");
                if (impactTarget is NPC targetNpc)
                {
                    targetNpc.shake(300);
                    targetNpc.jumpWithoutSound(2.5f);
                    targetNpc.doEmote(spawnHeartLaugh ? 32 : 16);
                }
                else if (impactTarget is Farmer targetFarmer)
                {
                    targetFarmer.jump(3f);
                    targetFarmer.doEmote(16);
                }
            }
        });
    }

    public static void LaunchSkippingPebble(GameLocation? loc, Vector2 startPixel, Vector2 endPixel)
    {
        if (loc == null) return;
        PlaySafeSound(loc, "throw");
        LittleThings.Throw(loc, Little.Stone, startPixel + new Vector2(0f, -24f), endPixel, ticks: 22, height: 36f, scale: 2f);
        _projectiles.Add(new FlyingProjectileTask
        {
            LocationName = loc.NameOrUniqueName,
            StartTick = ModEntry.CurrentTick,
            DurationTicks = 22,
            OnImpact = hitLoc =>
            {
                PlaySafeSound(hitLoc, "dropItemInWater");
                LittleThings.Splash(hitLoc, endPixel, 3f);
            }
        });
    }

    public static void SpawnSnowballExplosion(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        LittleThings.SnowBurst(loc, centerPixel);
    }

    public static void SpawnFirefliesSwarm(GameLocation? loc, Vector2 centerPixel, int count = 7)
    {
        if (loc == null) return;
        LittleThings.Fireflies(loc, centerPixel + new Vector2(32f, -16f), count * 2);
    }

    /// <summary>One shooting star that crosses the whole view, and two small ones after it.</summary>
    public static void SpawnShootingStars(GameLocation? loc, Vector2 near)
    {
        if (loc == null) return;
        var stars = new TemporaryAnimatedSprite[3];
        for (int i = 0; i < stars.Length; i++)
        {
            stars[i] = LittleThings.Make(Little.Meteor, near + new Vector2(-420f + i * 330f, -330f - i * 40f), scale: i == 0 ? 4f : 2f, loops: 5, delay: i * 520, motion: new Vector2(i == 0 ? 8.6f : 6.6f, i == 0 ? 5.6f : 4.3f), fade: 0.011f, pace: 55f);
            stars[i].lightId = $"juxxan.valleybuddies_Meteor_{i}_{ModEntry.CurrentTick}";
            stars[i].lightRadius = i == 0 ? 1.5f : 0.8f;
            stars[i].lightcolor = new Color(20, 14, 0);
        }
        LittleThings.Let(loc, stars);
    }

    public static void SpawnPetalShower(GameLocation? loc, Vector2 centerPixel, bool greenLeaves = false)
    {
        if (loc == null) return;
        LittleThings.Shower(loc, centerPixel + new Vector2(32f, 0f), greenLeaves ? Little.GreenLeaf : Little.Petal, 14);
        PlaySafeSound(loc, "shiny4");
    }

    public static void SpawnRainSplashAndSteam(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        LittleThings.Splash(loc, centerPixel + new Vector2(32f, 56f), 3f);
        LittleThings.Puffs(loc, centerPixel + new Vector2(32f, -24f), Color.White * 0.6f, 2, 2f, 0.45f);
    }

    public static void SpawnMusicalNote(GameLocation? loc, Vector2 headPixel, int colorVariant = 0)
    {
        if (loc == null) return;
        Color[] palette = { Color.Gold, Color.CornflowerBlue, Color.HotPink, Color.MediumSpringGreen };
        Color tint = palette[Math.Abs(colorVariant) % palette.Length];
        LittleThings.Notes(loc, headPixel + new Vector2(32f + Game1.random.Next(-30, 31), -72f), Game1.random.Next(4), tint);
    }

    public static void SpawnMusicalNotesWave(GameLocation? loc, NPC npc, int noteCount = 5)
    {
        if (loc == null || npc == null) return;
        int[] scale = { 200, 400, 700, 900, 1200, 900, 700, 400 };
        for (int i = 0; i < noteCount; i++)
        {
            int idx = i;
            ScheduleAfterTicks(idx * 14, () =>
            {
                if (npc.currentLocation != loc) return;
                PlayPitchedNoteCue(loc, "flute", scale[idx % scale.Length]);
                SpawnMusicalNote(loc, npc.Position, idx);
            });
        }
    }

    public static void SpawnDustPuff(GameLocation? loc, Vector2 feetPixel)
    {
        if (loc == null) return;
        LittleThings.Puffs(loc, feetPixel + new Vector2(32f, 40f), new Color(226, 200, 160) * 0.85f, 3, 2f, 0.35f, 0.6f);
    }

    public static void SpawnScuttlingBug(GameLocation? loc, Vector2 feetPixel)
    {
        if (loc == null) return;
        LittleThings.Let(loc, LittleThings.Make(Little.Beetle, feetPixel + new Vector2(-20f, 70f), scale: 2f, loops: 12, motion: new Vector2(1.7f, -0.12f), fade: 0.004f, depth: Math.Clamp((feetPixel.Y + 76f) / 10000f, 0.001f, 0.99f)));
        PlaySafeSound(loc, "dwop");
    }

    public static void SpawnWarmSteam(GameLocation? loc, Vector2 originPixel)
    {
        if (loc == null) return;
        LittleThings.Puffs(loc, originPixel + new Vector2(32f, -24f), new Color(255, 250, 238) * 0.7f, 4, 2f, 0.55f);
    }

    public static void SpawnBirthdayConfetti(GameLocation? loc, Vector2 centerPixel, int count = 12)
    {
        if (loc == null) return;
        LittleThings.Confetti(loc, centerPixel + new Vector2(32f, -36f), Math.Min(48, count * 3));
    }

    public static void SpawnSoapBubbles(GameLocation? loc, Vector2 headPixel, int count = 5)
    {
        if (loc == null) return;
        LittleThings.Bubbles(loc, headPixel + new Vector2(32f, -48f), count * 2);
        PlaySafeSound(loc, "dwop");
    }

    public static void SpawnDandelionPuffs(GameLocation? loc, Vector2 headPixel)
    {
        if (loc == null) return;
        var seeds = new TemporaryAnimatedSprite[11];
        for (int i = 0; i < seeds.Length; i++)
        {
            var drift = new Vector2(0.7f + i % 5 * 0.22f, -0.25f - i % 3 * 0.2f);
            seeds[i] = LittleThings.Make(Little.Seed, headPixel + new Vector2(32f + Game1.random.Next(-14, 15), -36f + Game1.random.Next(-10, 11)), scale: i % 3 == 0 ? 3f : 2f, loops: 4, delay: i * 90, motion: drift, pull: new Vector2(0.004f, i % 2 == 0 ? 0.004f : -0.002f), fade: 0.005f);
        }
        LittleThings.Let(loc, seeds);
    }

    public static void SpawnButterflyFlutter(GameLocation? loc, Vector2 npcPixel)
    {
        if (loc == null) return;
        var wings = new TemporaryAnimatedSprite[3];
        for (int i = 0; i < wings.Length; i++)
        {
            // yellow, blue and pink, each on its own way
            wings[i] = LittleThings.Sway(LittleThings.Make(Little.Butterfly, npcPixel + new Vector2(32f + i * 26f - 26f, -48f - i * 14f), scale: 4f, loops: 26, delay: i * 260, motion: new Vector2(0f, -0.4f - i * 0.12f), fade: 0.0028f, variant: i == 0 ? 2 : i - 1), 34f + i * 12f, 2600f + i * 500f);
        }
        LittleThings.Let(loc, wings);
    }

    public static void SpawnAutumnLeafExplosion(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        LittleThings.LeafBurst(loc, centerPixel + new Vector2(32f, 32f), 22);
        if (!PlaySafeSound(loc, "leafrustle"))
            PlaySafeSound(loc, "cut");
    }

    public static void SpawnColdBreathPuff(GameLocation? loc, Vector2 headPixel)
    {
        if (loc == null) return;
        LittleThings.Puffs(loc, headPixel + new Vector2(38f, -16f), Color.White * 0.65f, 1, 2f, 0.3f, 0.4f);
    }

    public static void SpawnSnowAngelSparks(GameLocation? loc, Vector2 feetPixel)
    {
        if (loc == null) return;
        SpawnSnowballExplosion(loc, feetPixel + new Vector2(0f, -12f));
        PlaySafeSound(loc, "snowyStep");
    }

    public static void SpawnTemporarySnowmanSprite(GameLocation? loc, Vector2 standTile)
    {
        if (loc == null) return;
        // Efímero (~20s como TemporaryAnimatedSprite puro, CERO modificación del save o loc.objects)
        Vector2 feet = new Vector2(standTile.X * 64f + 32f, standTile.Y * 64f + 58f);
        LittleThings.Let(loc, LittleThings.Make(Little.Snowman, feet - new Vector2(0f, 64f), scale: 4f, loops: 3, depth: Math.Clamp(feet.Y / 10000f, 0.001f, 0.99f)));
        LittleThings.SnowBurst(loc, feet - new Vector2(0f, 24f));
        PlaySafeSound(loc, "snowyStep");
    }
}
