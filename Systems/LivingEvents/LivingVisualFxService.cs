namespace ValleyBuddies.Systems.LivingEvents;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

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
        public Vector2 StartPixel { get; set; }
        public Vector2 EndPixel { get; set; }
        public ulong StartTick { get; set; }
        public ulong DurationTicks { get; set; }
        public Color Tint { get; set; }
        public float Scale { get; set; }
        public float ArcHeight { get; set; }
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
                try { cb(); } catch { }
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
                    try { proj.OnImpact?.Invoke(loc); } catch { }
                }
                continue;
            }

            if (gameTick % 2 == 0)
            {
                var loc = Game1.getLocationFromName(proj.LocationName);
                if (loc == null)
                {
                    _projectiles.RemoveAt(i);
                    continue;
                }

                float t = Math.Clamp((float)(gameTick - proj.StartTick) / Math.Max(1f, proj.DurationTicks), 0f, 1f);
                Vector2 pos = Vector2.Lerp(proj.StartPixel, proj.EndPixel, t);
                pos.Y -= (float)Math.Sin(t * Math.PI) * proj.ArcHeight;

                var orb = new TemporaryAnimatedSprite(
                    "LooseSprites\\Cursors",
                    new Rectangle(368, 226, 10, 10),
                    65f, 1, 1, pos, false, false, 1f, 0.08f, proj.Tint, proj.Scale, 0f, 0f, 0f);
                EmitSprites(loc, orb);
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

    public static void EmitSprites(GameLocation? loc, params TemporaryAnimatedSprite[] sprites)
    {
        if (loc == null || sprites == null || sprites.Length == 0) return;
        try
        {
            if (Game1.IsMultiplayer && Game1.Multiplayer != null)
                Game1.Multiplayer.broadcastSprites(loc, sprites);
            else
            {
                foreach (var s in sprites)
                    loc.TemporarySprites.Add(s);
            }
        }
        catch { }
    }

    public static void LaunchParabolicSnowball(GameLocation? loc, Vector2 fromStandingPixel, Vector2 toStandingPixel, Character? impactTarget, bool spawnHeartLaugh = false)
    {
        if (loc == null) return;
        Vector2 start = fromStandingPixel + new Vector2(-12f, -40f);
        Vector2 end = toStandingPixel + new Vector2(-12f, -32f);

        PlaySafeSound(loc, "throw");

        _projectiles.Add(new FlyingProjectileTask
        {
            LocationName = loc.NameOrUniqueName,
            StartPixel = start,
            EndPixel = end,
            StartTick = ModEntry.CurrentTick,
            DurationTicks = 28,
            Tint = Color.White,
            Scale = 3.2f,
            ArcHeight = 56f,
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
        _projectiles.Add(new FlyingProjectileTask
        {
            LocationName = loc.NameOrUniqueName,
            StartPixel = startPixel + new Vector2(0f, -24f),
            EndPixel = endPixel,
            StartTick = ModEntry.CurrentTick,
            DurationTicks = 22,
            Tint = Color.LightSlateGray,
            Scale = 2.0f,
            ArcHeight = 36f,
            OnImpact = hitLoc =>
            {
                PlaySafeSound(hitLoc, "dropItemInWater");
                var splash = new TemporaryAnimatedSprite(
                    "TileSheets\\animations",
                    new Rectangle(0, 0, 64, 64),
                    75f, 8, 1, endPixel - new Vector2(32f, 32f), false, false, 1f, 0f, Color.White, 1f, 0f, 0f, 0f);
                EmitSprites(hitLoc, splash);
            }
        });
    }

    public static void SpawnSnowballExplosion(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        var list = new List<TemporaryAnimatedSprite>(6);
        for (int i = 0; i < 6; i++)
        {
            float ang = (float)(i * Math.PI / 3.0);
            Vector2 mot = new Vector2((float)Math.Cos(ang) * 1.8f, (float)Math.Sin(ang) * 1.6f - 0.8f);
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(372, 1956, 10, 10),
                75f, 4, 1, centerPixel, false, false, 1f, 0.025f, Color.AliceBlue, 2.5f, 0f, 0f, 0f)
            {
                motion = mot,
                acceleration = new Vector2(0f, 0.08f)
            });
        }
        EmitSprites(loc, list.ToArray());
    }

    public static void SpawnBurnedSmoke(GameLocation? loc, Point stoveTile)
    {
        if (loc == null) return;
        Vector2 p = new Vector2(stoveTile.X * 64f + 24f, stoveTile.Y * 64f - 16f);
        var s1 = new TemporaryAnimatedSprite(10, p, Color.DimGray * 0.85f, 8, false, 90f) { scale = 2.4f, motion = new Vector2(0f, -0.6f) };
        var s2 = new TemporaryAnimatedSprite(10, p + new Vector2(10f, -10f), Color.DarkSlateGray * 0.7f, 8, false, 110f) { delayBeforeAnimationStart = 120, scale = 2.0f, motion = new Vector2(0.2f, -0.7f) };
        EmitSprites(loc, s1, s2);
        PlaySafeSound(loc, "fireball");
    }

    public static void SpawnFirefliesSwarm(GameLocation? loc, Vector2 centerPixel, int count = 7)
    {
        if (loc == null) return;
        var list = new List<TemporaryAnimatedSprite>(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 offset = new Vector2(Game1.random.Next(-96, 97), Game1.random.Next(-96, 48));
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(294, 1432, 16, 16),
                95f, 4, 3, centerPixel + offset, false, false, 1f, 0.01f, Color.Gold, 2.5f, 0.01f, 0f, 0f)
            {
                lightId = $"vb_ff_{i}_{ModEntry.CurrentTick}",
                lightRadius = 0.8f,
                motion = new Vector2((Game1.random.Next(-10, 11)) * 0.04f, -0.18f)
            });
        }
        EmitSprites(loc, list.ToArray());
    }

    public static void SpawnPetalShower(GameLocation? loc, Vector2 centerPixel, bool greenLeaves = false)
    {
        if (loc == null) return;
        var list = new List<TemporaryAnimatedSprite>(6);
        Color tint = greenLeaves ? Color.LimeGreen : Color.LightPink;
        for (int i = 0; i < 6; i++)
        {
            Vector2 pos = centerPixel + new Vector2(Game1.random.Next(-72, 73), Game1.random.Next(-88, -24));
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(294, 1432, 16, 16),
                110f, 4, 2, pos, false, false, 1f, 0.01f, tint, 2.2f, 0.01f, 0f, 0f)
            {
                delayBeforeAnimationStart = i * 70,
                motion = new Vector2((Game1.random.Next(-8, 9)) * 0.08f, 0.65f)
            });
        }
        EmitSprites(loc, list.ToArray());
        PlaySafeSound(loc, "shiny4");
    }

    public static void SpawnRainSplashAndSteam(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        var splash = new TemporaryAnimatedSprite(
            "TileSheets\\animations",
            new Rectangle(0, 0, 64, 64),
            75f, 8, 1, centerPixel - new Vector2(32f, 16f), false, false, 1f, 0f, Color.LightSkyBlue * 0.85f, 0.9f, 0f, 0f, 0f);
        var steam = new TemporaryAnimatedSprite(10, centerPixel + new Vector2(-12f, -44f), Color.WhiteSmoke * 0.7f, 8, false, 100f)
        {
            scale = 1.4f,
            motion = new Vector2(0f, -0.45f)
        };
        EmitSprites(loc, splash, steam);
    }

    public static void SpawnMusicalNote(GameLocation? loc, Vector2 headPixel, int colorVariant = 0)
    {
        if (loc == null) return;
        Color[] palette = { Color.Gold, Color.CornflowerBlue, Color.HotPink, Color.MediumSpringGreen };
        Color tint = palette[Math.Abs(colorVariant) % palette.Length];
        var note = new TemporaryAnimatedSprite(
            "LooseSprites\\Cursors",
            new Rectangle(575, 1953, 9, 10),
            120f, 1, 1, headPixel + new Vector2(Game1.random.Next(-16, 17), -64f),
            false, false, 1f, 0.015f, tint, 3.0f, 0f, 0f, 0f)
        {
            motion = new Vector2((Game1.random.Next(-6, 7)) * 0.05f, -0.7f)
        };
        EmitSprites(loc, note);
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
        var dust = new TemporaryAnimatedSprite(10, feetPixel + new Vector2(-12f, -8f), Color.SandyBrown * 0.8f, 8, false, 85f)
        {
            scale = 1.8f,
            motion = new Vector2(0.15f, -0.35f)
        };
        EmitSprites(loc, dust);
    }

    public static void SpawnShootingStar(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        Vector2 starStart = centerPixel + new Vector2(-140f, -240f);
        var star = new TemporaryAnimatedSprite(
            "LooseSprites\\Cursors",
            new Rectangle(354, 401, 7, 7),
            55f, 3, 2, starStart, false, false, 1f, 0.018f, Color.LightGoldenrodYellow, 4.2f, 0f, 0f, 0f)
        {
            motion = new Vector2(4.6f, 2.4f),
            lightId = $"vb_star_{ModEntry.CurrentTick}",
            lightRadius = 1.5f
        };
        EmitSprites(loc, star);
        if (!PlaySafeSound(loc, "yoba"))
            PlaySafeSound(loc, "crystal");
    }

    public static void SpawnScuttlingBug(GameLocation? loc, Vector2 feetPixel)
    {
        if (loc == null) return;
        var bug = new TemporaryAnimatedSprite(
            "LooseSprites\\Cursors",
            new Rectangle(372, 1956, 10, 10),
            65f, 4, 3, feetPixel + new Vector2(-24f, 0f), false, false, 1f, 0.02f, Color.SaddleBrown, 2.0f, 0f, 0f, 0f)
        {
            motion = new Vector2(3.6f, -0.6f)
        };
        EmitSprites(loc, bug);
        PlaySafeSound(loc, "dwop");
    }

    public static void SpawnWarmSteam(GameLocation? loc, Vector2 originPixel)
    {
        if (loc == null) return;
        var s1 = new TemporaryAnimatedSprite(10, originPixel + new Vector2(-8f, -40f), Color.White * 0.75f, 8, false, 105f) { scale = 1.4f, motion = new Vector2(0f, -0.45f) };
        var s2 = new TemporaryAnimatedSprite(10, originPixel + new Vector2(6f, -48f), Color.LightGoldenrodYellow * 0.65f, 8, false, 115f) { delayBeforeAnimationStart = 180, scale = 1.2f, motion = new Vector2(0.05f, -0.5f) };
        EmitSprites(loc, s1, s2);
    }

    public static void SpawnBirthdayConfetti(GameLocation? loc, Vector2 centerPixel, int count = 12)
    {
        if (loc == null) return;
        Color[] colors = { Color.HotPink, Color.Gold, Color.DeepSkyBlue, Color.LimeGreen, Color.OrangeRed, Color.Violet };
        var list = new List<TemporaryAnimatedSprite>(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 pos = centerPixel + new Vector2(Game1.random.Next(-64, 65), Game1.random.Next(-96, -24));
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(294, 1432, 16, 16),
                85f, 4, 3, pos, false, false, 1f, 0.01f, colors[i % colors.Length], 2.4f, 0f, 0f, 0f)
            {
                delayBeforeAnimationStart = i * 45,
                motion = new Vector2(Game1.random.Next(-14, 15) * 0.08f, -0.9f),
                acceleration = new Vector2(0f, 0.04f)
            });
        }
        EmitSprites(loc, list.ToArray());
    }

    public static void SpawnSoapBubbles(GameLocation? loc, Vector2 headPixel, int count = 5)
    {
        if (loc == null) return;
        var list = new List<TemporaryAnimatedSprite>(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 pos = headPixel + new Vector2(Game1.random.Next(-28, 29), -48f + Game1.random.Next(-12, 12));
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(368, 226, 10, 10),
                110f, 1, 2, pos, false, false, 1f, 0.01f, Color.LightCyan * 0.85f, 2.2f, 0.015f, 0f, 0f)
            {
                delayBeforeAnimationStart = i * 160,
                motion = new Vector2(Game1.random.Next(-6, 7) * 0.08f, -0.75f)
            });
        }
        EmitSprites(loc, list.ToArray());
        PlaySafeSound(loc, "dwop");
    }

    public static void SpawnDandelionPuffs(GameLocation? loc, Vector2 headPixel)
    {
        if (loc == null) return;
        var list = new List<TemporaryAnimatedSprite>(6);
        for (int i = 0; i < 6; i++)
        {
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(372, 1956, 10, 10),
                95f, 4, 3, headPixel + new Vector2(Game1.random.Next(-12, 13), -40f),
                false, false, 1f, 0.008f, Color.Ivory, 1.8f, 0f, 0f, 0f)
            {
                delayBeforeAnimationStart = i * 70,
                motion = new Vector2(0.7f + i * 0.1f, -0.35f - (i % 3) * 0.12f)
            });
        }
        EmitSprites(loc, list.ToArray());
    }

    public static void SpawnButterflyFlutter(GameLocation? loc, Vector2 npcPixel)
    {
        if (loc == null) return;
        var wing = new TemporaryAnimatedSprite(
            "LooseSprites\\Cursors",
            new Rectangle(256, 1849, 16, 16),
            75f, 4, 8, npcPixel + new Vector2(24f, -64f), false, false, 1f, 0.006f, Color.Goldenrod, 3.0f, 0f, 0f, 0f)
        {
            motion = new Vector2(0.45f, -0.35f)
        };
        EmitSprites(loc, wing);
    }

    public static void SpawnAutumnLeafExplosion(GameLocation? loc, Vector2 centerPixel)
    {
        if (loc == null) return;
        Color[] autumn = { Color.OrangeRed, Color.DarkOrange, Color.Gold, Color.Crimson };
        var list = new List<TemporaryAnimatedSprite>(8);
        for (int i = 0; i < 8; i++)
        {
            list.Add(new TemporaryAnimatedSprite(
                "LooseSprites\\Cursors",
                new Rectangle(294, 1432, 16, 16),
                95f, 4, 2, centerPixel + new Vector2(Game1.random.Next(-20, 21), -24f),
                false, false, 1f, 0.012f, autumn[i % autumn.Length], 2.6f, 0f, 0f, 0f)
            {
                motion = new Vector2(Game1.random.Next(-18, 19) * 0.09f, -1.6f),
                acceleration = new Vector2(0f, 0.06f)
            });
        }
        EmitSprites(loc, list.ToArray());
        if (!PlaySafeSound(loc, "leafrustle"))
            PlaySafeSound(loc, "cut");
    }

    public static void SpawnColdBreathPuff(GameLocation? loc, Vector2 headPixel)
    {
        if (loc == null) return;
        var puff = new TemporaryAnimatedSprite(10, headPixel + new Vector2(10f, -44f), Color.White * 0.7f, 8, false, 95f)
        {
            scale = 1.1f,
            motion = new Vector2(0.25f, -0.35f)
        };
        EmitSprites(loc, puff);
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
        Vector2 pos = new Vector2(standTile.X * 64f + 8f, standTile.Y * 64f - 32f);
        var baseSnow = new TemporaryAnimatedSprite(
            "LooseSprites\\Cursors",
            new Rectangle(368, 226, 10, 10),
            2000f, 1, 10, pos + new Vector2(8f, 24f), false, false, 0.9f, 0f, Color.White, 3.6f, 0f, 0f, 0f);
        var headSnow = new TemporaryAnimatedSprite(
            "LooseSprites\\Cursors",
            new Rectangle(368, 226, 10, 10),
            2000f, 1, 10, pos + new Vector2(12f, 4f), false, false, 0.91f, 0f, Color.Snow, 2.5f, 0f, 0f, 0f);
        EmitSprites(loc, baseSnow, headSnow);
        PlaySafeSound(loc, "snowyStep");
    }
}
