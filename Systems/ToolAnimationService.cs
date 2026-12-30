using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems;

/// <summary>
/// Universal tool animations and affection visual bursts for any NPC (Vanilla, SVE, and Custom)
/// using ephemeral TemporaryAnimatedSprite overlays without XML serialization risk.
/// </summary>
public static class ToolAnimationService
{
    private static bool OverlaysEnabled => ValleyBuddies.ModEntry.Config?.EnableToolVisualOverlays ?? true;

    private sealed class RemoteFishingRodState
    {
        public string LocationName { get; set; } = string.Empty;
        public Point WaterTile { get; set; }
        public bool IsExpert { get; set; }
        public ulong LastRippleTick { get; set; }
    }

    private static readonly Dictionary<string, RemoteFishingRodState> _remoteActiveFishingRods = new(StringComparer.OrdinalIgnoreCase);

    public static void Reset()
    {
        _remoteActiveFishingRods.Clear();
    }

    public static void SyncRemoteFishingState(string npcName, bool isFishing, string? locationName, Point waterTile, bool isExpert)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        if (!isFishing || waterTile == Point.Zero || string.IsNullOrWhiteSpace(locationName))
        {
            _remoteActiveFishingRods.Remove(npcName);
            return;
        }

        _remoteActiveFishingRods[npcName] = new RemoteFishingRodState
        {
            LocationName = locationName,
            WaterTile = waterTile,
            IsExpert = isExpert,
            LastRippleTick = ModEntry.CurrentTick
        };
    }

    public static void BroadcastFishingStop(GameLocation? loc, string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        _remoteActiveFishingRods.Remove(npcName);
        if (Game1.IsMultiplayer)
        {
            ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(
                loc?.NameOrUniqueName ?? string.Empty,
                npcName,
                "fish_stop",
                0,
                0);
        }
    }

    private static TemporaryAnimatedSprite CreateCenteredRowSprite(
        int row,
        Vector2 centerPixel,
        Color color,
        int animationLength,
        float intervalMs,
        float spriteScale = 1f,
        bool flipped = false)
    {
        Vector2 topLeft = centerPixel - new Vector2(32f * spriteScale, 32f * spriteScale);
        return new TemporaryAnimatedSprite(row, topLeft, color, animationLength, flipped, intervalMs)
        {
            scale = spriteScale,
            layerDepth = Math.Clamp((centerPixel.Y + 32f) / 10000f, 0.001f, 0.999f)
        };
    }

    /// <summary>
    /// Plays an animated pickaxe swing arc with debris sparks at the target tile.
    /// </summary>
    public static void PlayPickaxeSwing(GameLocation? loc, NPC? npc, Point targetTile, bool isMasterMiner = false, bool broadcast = true, string? toolItemId = null)
    {
        if (loc == null || npc == null || !OverlaysEnabled) return;

        string fallbackId = isMasterMiner ? "(T)GoldPickaxe" : "(T)Pickaxe";
        string resolvedId = !string.IsNullOrWhiteSpace(toolItemId) ? toolItemId : fallbackId;
        ParsedItemData? data = ItemRegistry.GetData(resolvedId) ?? ItemRegistry.GetData(fallbackId) ?? ItemRegistry.GetData("(T)Pickaxe");

        Vector2 tileCenter = new Vector2(targetTile.X * 64f + 32f, targetTile.Y * 64f + 32f);
        Vector2 npcPos = npc.Position;

        // Position overlay near NPC hand based on facing direction
        Vector2 toolPos = npc.FacingDirection switch
        {
            0 => new Vector2(npcPos.X + 8f, npcPos.Y - 24f),  // Up
            1 => new Vector2(npcPos.X + 40f, npcPos.Y + 8f),  // Right
            2 => new Vector2(npcPos.X + 16f, npcPos.Y + 36f), // Down
            _ => new Vector2(npcPos.X - 16f, npcPos.Y + 8f)   // Left
        };

        float startRot = npc.FacingDirection switch
        {
            0 => -0.7f,
            1 => -1.0f,
            2 => -0.4f,
            _ => 1.0f
        };
        float rotChange = (npc.FacingDirection == 3) ? -0.09f : 0.09f;
        bool flipped = (npc.FacingDirection == 3);

        if (data != null)
        {
            try
            {
                var sprite = new TemporaryAnimatedSprite(
                    data.TextureName,
                    data.GetSourceRect(),
                    animationInterval: 260f,
                    animationLength: 1,
                    numberOfLoops: 1,
                    position: toolPos,
                    flicker: false,
                    flipped: flipped,
                    layerDepth: (npc.StandingPixel.Y + 64) / 10000f,
                    alphaFade: 0.014f,
                    color: Color.White,
                    scale: 3.8f,
                    scaleChange: 0f,
                    rotation: startRot,
                    rotationChange: rotChange
                )
                {
                    totalNumberOfLoops = 1,
                    holdLastFrame = false
                };
                loc.temporarySprites.Add(sprite);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        // Sparks & rock dust centered cleanly on target tile
        try
        {
            loc.temporarySprites.Add(CreateCenteredRowSprite(46, tileCenter, Color.White, 8, 60f, spriteScale: 1.9f));
            Vector2 sparkCenter = tileCenter + new Vector2(Game1.random.Next(-6, 7), Game1.random.Next(-6, 7));
            loc.temporarySprites.Add(CreateCenteredRowSprite(12, sparkCenter, Color.LightGoldenrodYellow, 8, 70f, spriteScale: 1.0f));
            if (broadcast) loc.playSound("daggerswipe");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, npc.Name, "pickaxe", targetTile.X, targetTile.Y, isMasterMiner, toolItemId: resolvedId);
        }
    }

    /// <summary>
    /// Plays an animated axe swing arc with woodchip debris and tree shake if applicable.
    /// </summary>
    public static void PlayAxeSwing(GameLocation? loc, NPC? npc, Point targetTile, bool isMasterArtisan = false, bool broadcast = true, bool playSound = true, string? toolItemId = null)
    {
        if (loc == null || npc == null || !OverlaysEnabled) return;

        string fallbackId = isMasterArtisan ? "(T)SteelAxe" : "(T)Axe";
        string resolvedId = !string.IsNullOrWhiteSpace(toolItemId) ? toolItemId : fallbackId;
        ParsedItemData? data = ItemRegistry.GetData(resolvedId) ?? ItemRegistry.GetData(fallbackId) ?? ItemRegistry.GetData("(T)Axe");

        Vector2 tileCenter = new Vector2(targetTile.X * 64f + 32f, targetTile.Y * 64f + 32f);
        Vector2 npcPos = npc.Position;

        Vector2 toolPos = npc.FacingDirection switch
        {
            0 => new Vector2(npcPos.X + 8f, npcPos.Y - 24f),
            1 => new Vector2(npcPos.X + 40f, npcPos.Y + 8f),
            2 => new Vector2(npcPos.X + 16f, npcPos.Y + 36f),
            _ => new Vector2(npcPos.X - 16f, npcPos.Y + 8f)
        };

        float startRot = npc.FacingDirection switch
        {
            0 => -0.7f,
            1 => -1.0f,
            2 => -0.4f,
            _ => 1.0f
        };
        float rotChange = (npc.FacingDirection == 3) ? -0.09f : 0.09f;
        bool flipped = (npc.FacingDirection == 3);

        if (data != null)
        {
            try
            {
                var sprite = new TemporaryAnimatedSprite(
                    data.TextureName,
                    data.GetSourceRect(),
                    animationInterval: 260f,
                    animationLength: 1,
                    numberOfLoops: 1,
                    position: toolPos,
                    flicker: false,
                    flipped: flipped,
                    layerDepth: (npc.StandingPixel.Y + 64) / 10000f,
                    alphaFade: 0.014f,
                    color: Color.White,
                    scale: 3.8f,
                    scaleChange: 0f,
                    rotation: startRot,
                    rotationChange: rotChange
                )
                {
                    totalNumberOfLoops = 1,
                    holdLastFrame = false
                };
                loc.temporarySprites.Add(sprite);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        // Woodchips centered on target tile
        try
        {
            Vector2 chipCenter = tileCenter + new Vector2(Game1.random.Next(-6, 7), Game1.random.Next(-6, 7));
            loc.temporarySprites.Add(CreateCenteredRowSprite(12, chipCenter, Color.SandyBrown, 8, 70f, spriteScale: 1.0f));
            if (broadcast && playSound) loc.playSound("axchop");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, npc.Name, "axe", targetTile.X, targetTile.Y, isMasterArtisan, toolItemId: resolvedId);
        }
    }

    /// <summary>
    /// v8.6.0 Plays an animated hoe swing arc with dirt clod burst at the target tile (0 Harmony patches).
    /// </summary>
    public static void PlayHoeSwing(GameLocation? loc, NPC? npc, Point targetTile, bool broadcast = true, bool playSound = true, string? toolItemId = null)
    {
        if (loc == null || npc == null || !OverlaysEnabled) return;

        string resolvedId = !string.IsNullOrWhiteSpace(toolItemId) ? toolItemId : "(T)Hoe";
        ParsedItemData? data = ItemRegistry.GetData(resolvedId) ?? ItemRegistry.GetData("(T)Hoe");

        Vector2 tileCenter = new Vector2(targetTile.X * 64f + 32f, targetTile.Y * 64f + 32f);
        Vector2 npcPos = npc.Position;

        Vector2 toolPos = npc.FacingDirection switch
        {
            0 => new Vector2(npcPos.X + 8f, npcPos.Y - 22f),
            1 => new Vector2(npcPos.X + 38f, npcPos.Y + 10f),
            2 => new Vector2(npcPos.X + 16f, npcPos.Y + 36f),
            _ => new Vector2(npcPos.X - 14f, npcPos.Y + 10f)
        };

        float startRot = npc.FacingDirection switch
        {
            0 => -0.75f,
            1 => -0.95f,
            2 => -0.45f,
            _ => 0.95f
        };
        float rotChange = (npc.FacingDirection == 3) ? -0.09f : 0.09f;
        bool flipped = (npc.FacingDirection == 3);

        if (data != null)
        {
            try
            {
                var sprite = new TemporaryAnimatedSprite(
                    data.TextureName,
                    data.GetSourceRect(),
                    animationInterval: 260f,
                    animationLength: 1,
                    numberOfLoops: 1,
                    position: toolPos,
                    flicker: false,
                    flipped: flipped,
                    layerDepth: (npc.StandingPixel.Y + 64) / 10000f,
                    alphaFade: 0.014f,
                    color: Color.White,
                    scale: 3.7f,
                    scaleChange: 0f,
                    rotation: startRot,
                    rotationChange: rotChange
                )
                {
                    totalNumberOfLoops = 1,
                    holdLastFrame = false
                };
                loc.temporarySprites.Add(sprite);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        // Fresh soil clods & earth burst centered on tilled tile
        try
        {
            Vector2 clod1 = tileCenter + new Vector2(Game1.random.Next(-6, 7), Game1.random.Next(-6, 7));
            loc.temporarySprites.Add(CreateCenteredRowSprite(12, clod1, Color.SaddleBrown, 8, 70f, spriteScale: 1.15f));
            loc.temporarySprites.Add(CreateCenteredRowSprite(6, tileCenter, Color.BurlyWood * 0.85f, 8, 65f, spriteScale: 1.1f));
            if (broadcast && playSound) loc.playSound("hoeHit", targetTile.ToVector2());
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, npc.Name, "hoe", targetTile.X, targetTile.Y, toolItemId: resolvedId);
        }
    }

    /// <summary>
    /// Plays an animated watering can pouring animation with water droplets over the target tile.
    /// </summary>
    public static void PlayWateringCanPour(GameLocation? loc, NPC? npc, Point targetTile, bool broadcast = true, bool playSound = true)
    {
        if (loc == null || npc == null || !OverlaysEnabled) return;

        ParsedItemData? data = ItemRegistry.GetData("(T)WateringCan");
        Vector2 tileCenter = new Vector2(targetTile.X * 64f + 32f, targetTile.Y * 64f + 32f);
        Vector2 npcPos = npc.Position;

        Vector2 toolPos = npc.FacingDirection switch
        {
            0 => new Vector2(npcPos.X + 12f, npcPos.Y - 12f),
            1 => new Vector2(npcPos.X + 36f, npcPos.Y + 16f),
            2 => new Vector2(npcPos.X + 18f, npcPos.Y + 36f),
            _ => new Vector2(npcPos.X - 12f, npcPos.Y + 16f)
        };

        float rot = (npc.FacingDirection == 3) ? -0.4f : 0.4f;
        bool flipped = (npc.FacingDirection == 3);

        if (data != null)
        {
            try
            {
                var sprite = new TemporaryAnimatedSprite(
                    data.TextureName,
                    data.GetSourceRect(),
                    animationInterval: 300f,
                    animationLength: 1,
                    numberOfLoops: 1,
                    position: toolPos,
                    flicker: false,
                    flipped: flipped,
                    layerDepth: (npc.StandingPixel.Y + 64) / 10000f,
                    alphaFade: 0.03f,
                    color: Color.White,
                    scale: 3.2f,
                    scaleChange: 0f,
                    rotation: rot,
                    rotationChange: 0f
                )
                {
                    totalNumberOfLoops = 1,
                    holdLastFrame = false
                };
                loc.temporarySprites.Add(sprite);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        // Blue water droplets centered cleanly on the target tile
        try
        {
            loc.temporarySprites.Add(CreateCenteredRowSprite(13, tileCenter, Color.LightSkyBlue, 6, 70f, spriteScale: 1.6f));
            var secondDrop = CreateCenteredRowSprite(13, tileCenter + new Vector2(6f, -4f), Color.LightCyan, 6, 80f, spriteScale: 1.3f);
            secondDrop.delayBeforeAnimationStart = 60;
            loc.temporarySprites.Add(secondDrop);
            if (broadcast && playSound) loc.playSound("wateringCan");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, npc.Name, "water", targetTile.X, targetTile.Y);
        }
    }

    /// <summary>
    /// Plays an animated weapon swing sweep towards the target position.
    /// </summary>
    public static void PlayWeaponSwing(GameLocation? loc, NPC? npc, Vector2 targetPixelPos, bool broadcast = true, string? toolItemId = null)
    {
        if (loc == null || npc == null || !OverlaysEnabled) return;

        string resolvedId = !string.IsNullOrWhiteSpace(toolItemId) ? toolItemId : "(W)4";
        ParsedItemData? data = ItemRegistry.GetData(resolvedId) ?? ItemRegistry.GetData("(W)4") ?? ItemRegistry.GetData("(W)0");
        Vector2 npcPos = npc.Position;

        Vector2 diff = targetPixelPos - npcPos;
        float angle = (float)Math.Atan2(diff.Y, diff.X);

        if (data != null)
        {
            try
            {
                var sprite = new TemporaryAnimatedSprite(
                    data.TextureName,
                    data.GetSourceRect(),
                    animationInterval: 240f,
                    animationLength: 1,
                    numberOfLoops: 1,
                    position: npcPos + new Vector2(16f, 16f),
                    flicker: false,
                    flipped: false,
                    layerDepth: (npc.StandingPixel.Y + 64) / 10000f,
                    alphaFade: 0.016f,
                    color: Color.White,
                    scale: 3.9f,
                    scaleChange: 0f,
                    rotation: angle - 0.9f,
                    rotationChange: 0.11f
                )
                {
                    totalNumberOfLoops = 1,
                    holdLastFrame = false
                };
                loc.temporarySprites.Add(sprite);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        try
        {
            if (broadcast) loc.playSound("daggerswipe");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            Point p = new Point((int)(targetPixelPos.X / 64f), (int)(targetPixelPos.Y / 64f));
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, npc.Name, "weapon", p.X, p.Y, toolItemId: resolvedId);
        }
    }

    /// <summary>
    /// Plays gentle columns of steam rising from the stove/kitchen.
    /// </summary>
    public static void PlayCookingSteamEffect(GameLocation? loc, Point stoveTile, bool broadcast = true)
    {
        if (loc == null || !OverlaysEnabled) return;

        Vector2 stovePixel = new Vector2(stoveTile.X * 64f + 24f, stoveTile.Y * 64f - 16f);
        try
        {
            for (int i = 0; i < 4; i++)
                loc.temporarySprites.Add(Effects.LittleThings.Make(Effects.Little.Puff, stovePixel + new Vector2(8f + i % 2 * 12f, -4f), Color.White * (0.75f - i * 0.1f), 3f, delay: i * 190, motion: new Vector2(i % 2 * 0.24f - 0.12f, -0.7f), flipped: i % 2 == 1));
            if (broadcast) loc.playSound("fireball");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, string.Empty, "steam", stoveTile.X, stoveTile.Y);
        }
    }

    /// <summary>
    /// Plays gentle dishwashing bubble particles and subtle water sloshing at the kitchen sink / counter.
    /// </summary>
    public static void PlayDishwashingBubbles(GameLocation? loc, Point counterTile, bool broadcast = true)
    {
        if (loc == null || !OverlaysEnabled) return;

        try
        {
            Vector2 tileCenter = new Vector2(counterTile.X * 64f + 32f, counterTile.Y * 64f + 16f);

            for (int i = 0; i < 4; i++)
            {
                loc.temporarySprites.Add(Effects.LittleThings.Make(
                    Effects.Little.Bubble,
                    tileCenter + new Vector2(Game1.random.Next(-16, 17), Game1.random.Next(-10, 11)),
                    scale: i % 3 == 0 ? 2f : 1.5f,
                    delay: i * 110,
                    motion: new Vector2((float)(Game1.random.NextDouble() * 0.8 - 0.4), -0.5f - (float)Game1.random.NextDouble() * 0.5f),
                    pace: 110f));
            }

            if (broadcast && Game1.random.NextDouble() < 0.35)
            {
                loc.playSound("waterSlosh");
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, string.Empty, "dishes", counterTile.X, counterTile.Y);
        }
    }

    /// <summary>
    /// Plays gentle tidying sparkles and dust puffs at furniture, counters, or bookcases.
    /// </summary>
    public static void PlayTidyingSparkles(GameLocation? loc, Point furnitureTile, bool broadcast = true)
    {
        if (loc == null || !OverlaysEnabled) return;

        try
        {
            Vector2 tileCenter = new Vector2(furnitureTile.X * 64f + 32f, furnitureTile.Y * 64f + 32f);

            bool dust = Game1.random.NextDouble() < 0.5;
            loc.temporarySprites.Add(Effects.LittleThings.Make(
                dust ? Effects.Little.Puff : Effects.Little.Sparkle,
                tileCenter + new Vector2(Game1.random.Next(-18, 19), Game1.random.Next(-18, 19)),
                dust ? new Color(236, 224, 200) * 0.7f : new Color(255, 248, 200),
                dust ? 1.5f : 3f,
                motion: new Vector2((float)(Game1.random.NextDouble() * 0.6 - 0.3), -0.4f)));

            if (broadcast && Game1.random.NextDouble() < 0.25)
            {
                loc.playSound("shiny4");
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, string.Empty, "tidy", furnitureTile.X, furnitureTile.Y);
        }
    }

    /// <summary>
    /// Plays an affectionate visual burst (kiss or hug) with floating hearts, real sprite animation, and gentle sound.
    /// </summary>
    public static void PlayAffectionBurst(GameLocation? loc, NPC? npc, Farmer? target, bool isKiss, bool broadcast = true, bool playPlayerLean = true)
    {
        if (loc == null || npc == null || target == null) return;

        try
        {
            if (isKiss)
            {
                var charData = npc.GetData();
                int kissFrame = charData?.KissSpriteIndex ?? 28;
                bool kissFacingRight = charData?.KissSpriteFacingRight ?? true;

                bool playerIsLeft = target.StandingPixel.X <= npc.StandingPixel.X;
                int npcFacing = playerIsLeft ? 3 : 1;
                int playerFacing = playerIsLeft ? 1 : 3;

                npc.faceDirection(npcFacing);

                bool flipNpc = (npcFacing == 1) ? !kissFacingRight : kissFacingRight;

                int totalFrames = (npc.Sprite?.Texture != null)
                    ? (npc.Sprite.Texture.Width / Math.Max(1, npc.Sprite.SpriteWidth)) * (npc.Sprite.Texture.Height / Math.Max(1, npc.Sprite.SpriteHeight))
                    : 0;
                bool validKissFrame = totalFrames > 0 && kissFrame >= 0 && kissFrame < totalFrames;

                if (broadcast)
                {
                    npc.Halt();
                    npc.controller = null;
                    npc.movementPause = 650;
                }

                if (Execution.NpcActionExecutor.Instance != null && Execution.NpcActionExecutor.Instance.TryGetCompanionState(npc.Name, out var comp))
                {
                    comp.AffectionAnimationUntilTick = ModEntry.CurrentTick + 42UL; // ~650 ms a 60 ticks/s
                }

                if (validKissFrame && npc.Sprite != null)
                {
                    npc.Sprite.setCurrentAnimation(new List<FarmerSprite.AnimationFrame>
                    {
                        new FarmerSprite.AnimationFrame(kissFrame, 650, secondaryArm: false, flip: flipNpc, frameBehavior: null, behaviorAtEndOfFrame: true)
                    });
                }

                if (playPlayerLean && target == Game1.player && !target.isRidingHorse() && !target.UsingTool)
                {
                    target.completelyStopAnimatingOrDoingAction();
                    target.Halt();
                    target.faceDirection(playerFacing);
                    target.FarmerSprite.setCurrentSingleFrame(101, 650, secondaryArm: false, flip: playerFacing == 3);
                    target.freezePause = 650;
                }
            }
            else
            {
                if (broadcast)
                {
                    npc.Halt();
                    npc.controller = null;
                    npc.faceGeneralDirection(target.Position);
                    npc.movementPause = 500;
                }
                npc.jumpWithoutSound(2.2f);

                if (Execution.NpcActionExecutor.Instance != null && Execution.NpcActionExecutor.Instance.TryGetCompanionState(npc.Name, out var comp))
                {
                    comp.AffectionAnimationUntilTick = ModEntry.CurrentTick + 32UL;
                }
            }

            Vector2 midPos = new Vector2(
                (npc.Position.X + target.Position.X) / 2f + 16f,
                Math.Min(npc.Position.Y, target.Position.Y) - 16f
            );

            // Floating heart particles
            loc.temporarySprites.Add(new TemporaryAnimatedSprite(
                @"LooseSprites\Cursors",
                new Rectangle(211, 428, 7, 6),
                midPos,
                false,
                0.015f,
                Color.White
            )
            {
                scale = 4f,
                motion = new Vector2(0f, -1.2f),
                acceleration = new Vector2(0f, -0.02f)
            });

            loc.temporarySprites.Add(new TemporaryAnimatedSprite(
                @"LooseSprites\Cursors",
                new Rectangle(211, 428, 7, 6),
                midPos + new Vector2(16f, 8f),
                false,
                0.015f,
                Color.White
            )
            {
                scale = 3.5f,
                motion = new Vector2(0.2f, -1.4f),
                delayBeforeAnimationStart = 120
            });

            if (broadcast)
            {
                loc.playSound("dwop");
                if (!npc.IsEmoting) npc.doEmote(20); // Heart
                if (!target.IsEmoting) target.doEmote(20);
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            Point p = target.TilePoint;
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(
                loc.NameOrUniqueName,
                npc.Name,
                isKiss ? "kiss" : "hug",
                p.X,
                p.Y,
                targetFarmerId: target.UniqueMultiplayerID);
        }
    }

    /// <summary>
    /// Handles incoming remote visual effect from a peer on the same location.
    /// </summary>
    public static void HandleRemoteVisualEffect(Multiplayer.ToolVisualEffectMessage msg)
    {
        if (msg == null) return;

        // Fishing persistent state must update even when Farmhand is currently in another map (for late entry)
        if (msg.EffectKind == "fish_stop")
        {
            if (!string.IsNullOrWhiteSpace(msg.NpcName))
                _remoteActiveFishingRods.Remove(msg.NpcName);
            return;
        }

        Point targetTile = new Point(msg.TargetTileX, msg.TargetTileY);
        if (msg.EffectKind == "fish_cast")
        {
            SyncRemoteFishingState(msg.NpcName, true, msg.LocationName, targetTile, msg.ExtraFlag);
        }

        if (Game1.currentLocation?.NameOrUniqueName != msg.LocationName) return;

        var loc = Game1.currentLocation;
        var npc = !string.IsNullOrEmpty(msg.NpcName) ? loc.characters.FirstOrDefault(c => c.Name.Equals(msg.NpcName, StringComparison.OrdinalIgnoreCase)) : null;

        switch (msg.EffectKind)
        {
            case "pickaxe":
                PlayPickaxeSwing(loc, npc, targetTile, msg.ExtraFlag, broadcast: false, toolItemId: msg.ToolItemId);
                break;
            case "axe":
                PlayAxeSwing(loc, npc, targetTile, msg.ExtraFlag, broadcast: false, toolItemId: msg.ToolItemId);
                break;
            case "hoe":
                PlayHoeSwing(loc, npc, targetTile, broadcast: false, toolItemId: msg.ToolItemId);
                break;
            case "water":
                PlayWateringCanPour(loc, npc, targetTile, broadcast: false);
                break;
            case "weapon":
                PlayWeaponSwing(loc, npc, new Vector2(targetTile.X * 64f + 32f, targetTile.Y * 64f + 32f), broadcast: false, toolItemId: msg.ToolItemId);
                break;
            case "steam":
                PlayCookingSteamEffect(loc, targetTile, broadcast: false);
                break;
            case "dishes":
                PlayDishwashingBubbles(loc, targetTile, broadcast: false);
                break;
            case "tidy":
                PlayTidyingSparkles(loc, targetTile, broadcast: false);
                break;
            case "kiss":
            {
                var realTarget = msg.TargetFarmerId != 0 ? Game1.GetPlayer(msg.TargetFarmerId, onlyOnline: true) : null;
                if (npc != null && realTarget != null)
                    PlayAffectionBurst(loc, npc, realTarget, isKiss: true, broadcast: false, playPlayerLean: false);
                break;
            }
            case "hug":
            {
                var realTarget = msg.TargetFarmerId != 0 ? Game1.GetPlayer(msg.TargetFarmerId, onlyOnline: true) : null;
                if (npc != null && realTarget != null)
                    PlayAffectionBurst(loc, npc, realTarget, isKiss: false, broadcast: false, playPlayerLean: false);
                break;
            }
            case "fish_cast":
                if (npc != null) PlayFishingCastAndBobber(loc, npc, targetTile, msg.ExtraFlag, broadcast: false);
                break;
        }
    }

    /// <summary>
    /// Plays an animated fishing cast overlay with splash at the target water tile.
    /// </summary>
    public static void PlayFishingCastAndBobber(GameLocation? loc, NPC? npc, Point waterTile, bool isExpert = false, bool broadcast = true)
    {
        if (loc == null || npc == null || !OverlaysEnabled) return;

        string toolId = isExpert ? "(T)IridiumRod" : "(T)BambooPole";
        ParsedItemData? data = ItemRegistry.GetData(toolId) ?? ItemRegistry.GetData("(T)BambooPole");

        Vector2 bobberCenter = new Vector2(waterTile.X * 64f + 32f, waterTile.Y * 64f + 28f);
        Vector2 npcPos = npc.Position;

        Vector2 toolPos = npc.FacingDirection switch
        {
            0 => new Vector2(npcPos.X + 8f, npcPos.Y - 24f),
            1 => new Vector2(npcPos.X + 36f, npcPos.Y + 8f),
            2 => new Vector2(npcPos.X + 16f, npcPos.Y + 36f),
            _ => new Vector2(npcPos.X - 16f, npcPos.Y + 8f)
        };

        float startRot = npc.FacingDirection switch
        {
            0 => -0.6f,
            1 => -0.8f,
            2 => 0.3f,
            _ => 0.8f
        };
        float rotChange = (npc.FacingDirection == 3) ? -0.06f : 0.06f;
        bool flipped = (npc.FacingDirection == 3);

        if (data != null)
        {
            try
            {
                var sprite = new TemporaryAnimatedSprite(
                    data.TextureName,
                    data.GetSourceRect(),
                    animationInterval: 260f,
                    animationLength: 1,
                    numberOfLoops: 1,
                    position: toolPos,
                    flicker: false,
                    flipped: flipped,
                    layerDepth: (npc.StandingPixel.Y + 64) / 10000f,
                    alphaFade: 0.015f,
                    color: Color.White,
                    scale: 3.5f,
                    scaleChange: 0f,
                    rotation: startRot,
                    rotationChange: rotChange
                )
                {
                    totalNumberOfLoops = 1,
                    holdLastFrame = false
                };
                loc.temporarySprites.Add(sprite);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        try
        {
            if (broadcast) loc.playSound("cast");
            // Water splash centered exactly on the live bobber anchor
            loc.temporarySprites.Add(CreateCenteredRowSprite(28, bobberCenter, Color.White, 4, 80f, spriteScale: 1.4f));
            if (broadcast) loc.playSound("dropItemInWater");
            PlayFishingBobberPulse(loc, waterTile);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (broadcast && Game1.IsMultiplayer)
        {
            ValleyBuddies.ModEntry.MultiplayerSync?.BroadcastToolVisualEffect(loc.NameOrUniqueName, npc.Name, "fish_cast", waterTile.X, waterTile.Y, isExpert);
        }
    }

    /// <summary>
    /// Plays an ephemeral water ripple centered on the live bobber anchor while DrawActiveFishingRods renders the tackle.
    /// </summary>
    public static void PlayFishingBobberPulse(GameLocation? loc, Point waterTile)
    {
        if (loc == null || !OverlaysEnabled) return;
        Vector2 bobberCenter = new Vector2(waterTile.X * 64f + 32f, waterTile.Y * 64f + 28f);
        try
        {
            loc.temporarySprites.Add(CreateCenteredRowSprite(29, bobberCenter, Color.LightSkyBlue, 4, 100f, spriteScale: 1.15f));
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }

    /// <summary>
    /// v7.1.0 Persistent World_Sorted renderer: draws the held fishing rod, taut line, and live bobber
    /// for any companion currently fishing in the active location. Zero Harmony patches, 100% save-safe.
    /// </summary>
    public static void DrawActiveFishingRods(SpriteBatch b, GameLocation? loc)
    {
        if (b == null || loc == null || !Context.IsWorldReady || !OverlaysEnabled)
            return;
        if (ModEntry.Config?.EnableMod == false)
            return;
        if (loc.characters == null || loc.characters.Count == 0 || NpcActionExecutor.Instance == null)
            return;

        const float rodScale = 3.4f;

        for (int i = 0; i < loc.characters.Count; i++)
        {
            NPC? npc = loc.characters[i];
            if (npc == null || !npc.IsVillager || npc.IsInvisible || npc.isSleeping.Value)
                continue;

            bool hasFishing = NpcActionExecutor.Instance.TryGetActiveFishingVisual(npc.Name, out Point waterTile, out bool isExpert);
            if (!hasFishing && _remoteActiveFishingRods.TryGetValue(npc.Name, out var remoteState))
            {
                if (string.Equals(remoteState.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase) && remoteState.WaterTile != Point.Zero)
                {
                    waterTile = remoteState.WaterTile;
                    isExpert = remoteState.IsExpert;
                    hasFishing = true;
                    if (ModEntry.CurrentTick >= remoteState.LastRippleTick + 150UL)
                    {
                        remoteState.LastRippleTick = ModEntry.CurrentTick;
                        PlayFishingBobberPulse(loc, waterTile);
                    }
                }
            }
            if (!hasFishing)
                continue;

            string toolId = isExpert ? "(T)IridiumRod" : "(T)BambooPole";
            ParsedItemData? rodData = ItemRegistry.GetData(toolId) ?? ItemRegistry.GetData("(T)BambooPole");
            Texture2D? rodTex = rodData?.GetTexture();
            if (rodData == null || rodTex == null)
                continue;

            float sway = (float)Math.Sin((ModEntry.CurrentTick + (ulong)(i * 11)) * 0.06) * 0.045f;
            float bobOffset = (float)Math.Sin((ModEntry.CurrentTick + (ulong)(i * 13)) * 0.10) * 3.0f;

            bool flipped = npc.FacingDirection == 3;
            Vector2 handWorld;
            float rot;
            float rodDepth;

            switch (npc.FacingDirection)
            {
                case 0: // Up
                    handWorld = new Vector2(npc.Position.X + 40f, npc.Position.Y - 4f);
                    rot = -0.45f + sway;
                    rodDepth = Math.Clamp((npc.StandingPixel.Y - 4f) / 10000f, 0.002f, 0.997f);
                    break;
                case 1: // Right
                    handWorld = new Vector2(npc.Position.X + 44f, npc.Position.Y + 14f);
                    rot = 0.08f + sway;
                    rodDepth = Math.Clamp((npc.StandingPixel.Y + 24f) / 10000f, 0.002f, 0.997f);
                    break;
                case 3: // Left
                    handWorld = new Vector2(npc.Position.X + 20f, npc.Position.Y + 14f);
                    rot = -0.08f - sway;
                    rodDepth = Math.Clamp((npc.StandingPixel.Y + 24f) / 10000f, 0.002f, 0.997f);
                    break;
                default: // Down (2)
                    handWorld = new Vector2(npc.Position.X + 42f, npc.Position.Y + 22f);
                    rot = 0.65f + sway;
                    rodDepth = Math.Clamp((npc.StandingPixel.Y + 28f) / 10000f, 0.002f, 0.997f);
                    break;
            }

            Vector2 handScreen = Game1.GlobalToLocal(Game1.viewport, handWorld);
            Vector2 origin = flipped ? new Vector2(14f, 14f) : new Vector2(2f, 14f);

            b.Draw(
                rodTex,
                handScreen,
                rodData.GetSourceRect(),
                Color.White,
                rot,
                origin,
                rodScale,
                flipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
                rodDepth);

            // Compute pixel-accurate rod tip after 2D rotation around the handle origin
            Vector2 localTip = flipped
                ? new Vector2(-12f * rodScale, -12f * rodScale)
                : new Vector2(12f * rodScale, -12f * rodScale);
            float cos = (float)Math.Cos(rot);
            float sin = (float)Math.Sin(rot);
            Vector2 rodTipScreen = handScreen + new Vector2(
                localTip.X * cos - localTip.Y * sin,
                localTip.X * sin + localTip.Y * cos);

            Vector2 bobberWorld = new Vector2(waterTile.X * 64f + 32f, waterTile.Y * 64f + 28f + bobOffset);
            Vector2 bobberScreen = Game1.GlobalToLocal(Game1.viewport, bobberWorld);

            Vector2 lineDelta = bobberScreen - rodTipScreen;
            float lineLen = lineDelta.Length();
            if (lineLen > 2f && Game1.staminaRect != null)
            {
                float lineAngle = (float)Math.Atan2(lineDelta.Y, lineDelta.X);
                b.Draw(
                    Game1.staminaRect,
                    rodTipScreen,
                    new Rectangle(0, 0, 1, 1),
                    Color.White * 0.80f,
                    lineAngle,
                    new Vector2(0f, 0.5f),
                    new Vector2(lineLen, 2f),
                    SpriteEffects.None,
                    Math.Min(0.999f, rodDepth + 0.0002f));
            }

            if (Game1.mouseCursors != null)
            {
                float bobberDepth = Math.Clamp((waterTile.Y * 64f + 32f) / 10000f + 0.001f, 0.002f, 0.998f);
                b.Draw(
                    Game1.mouseCursors,
                    bobberScreen,
                    new Rectangle(170, 1903, 7, 8),     // the red and white float of the game
                    Color.White,
                    0f,
                    new Vector2(3.5f, 4f),
                    4f,
                    SpriteEffects.None,
                    bobberDepth);
            }
        }
    }
}
