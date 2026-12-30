using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>Children who already walk grow a little every couple of weeks. Only the drawing changes: nothing is written in the save.</summary>
internal static class TallerChildren
{
    internal static void Apply(Harmony harmony, IMonitor monitor)
    {
        var put = new GamePatch(harmony, typeof(TallerChildren), monitor);
        put.On("Child.draw", static () => AccessTools.Method(typeof(Child), "draw", new[] { typeof(SpriteBatch) }), prefix: nameof(BeforeDraw));
        put.Tell();
    }

    /// <summary>How far the hat goes down with each picture, and where it looks, as the game does it.</summary>
    private static (float Down, float Aside, int Side) HatOf(int frame) => frame switch
    {
        1 => (-4f, 0f, 2), 3 or 18 or 19 => (4f, 0f, 2), 4 or 6 or 20 => (0f, 0f, 1), 5 => (-4f, 0f, 1), 7 => (4f, 0f, 1),
        21 => (4f, -4f, 1), 22 => (8f, -8f, 1), 23 => (12f, -8f, 1), 8 or 10 => (0f, 0f, 0), 9 => (-4f, 0f, 0), 11 => (4f, 0f, 0),
        12 or 14 => (0f, 0f, 3), 13 => (4f, 0f, 3), 15 => (-4f, 0f, 3), _ => (0f, 0f, 2)
    };

    private static bool BeforeDraw(Child __instance, SpriteBatch b)
    {
        try
        {
            if (__instance.IsInvisible || __instance.swimming.Value || Little.LiftOf(__instance) is not (> 0 and var lift) || __instance.Sprite?.Texture is not { IsDisposed: false } sheet)
                return true;
            Texture2D taller = Little.Stretch(sheet, lift);
            if (ReferenceEquals(taller, sheet))
                return true;
            if (!Utility.isOnScreen(__instance.Position, 128))
                return false;
            float layer = Math.Max(0f, __instance.drawOnTop ? 0.991f : __instance.StandingPixel.Y / 10000f);
            Vector2 corner = __instance.getLocalPosition(Game1.viewport), shake = __instance.shakeTimer > 0 ? new Vector2(Game1.random.Next(-1, 2), Game1.random.Next(-1, 2)) : Vector2.Zero;
            b.Draw(taller, corner + new Vector2(__instance.GetSpriteWidthForPositioning() * 4 / 2, __instance.GetBoundingBox().Height / 2) + shake, __instance.Sprite.SourceRect, Color.White, __instance.rotation,
                new Vector2(__instance.Sprite.SpriteWidth / 2, __instance.Sprite.SpriteHeight * 3f / 4f), Math.Max(0.2f, __instance.Scale) * 4f, __instance.flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, layer);
            if (__instance.IsEmoting && !Game1.eventUp)
            {
                int emote = __instance.CurrentEmoteIndex * 16, wide = Game1.emoteSpriteSheet.Width;
                b.Draw(Game1.emoteSpriteSheet, corner - new Vector2(0f, 96f + lift * 4f), new Rectangle(emote % wide, emote / wide * 16, 16, 16), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer);
            }
            if (__instance.hat.Value is { } hat)
            {
                (float down, float aside, int side) = HatOf(__instance.Sprite.CurrentFrame);
                hat.draw(b, corner + new Vector2(-6f + aside, -54f + down - lift * 4f) + shake, 1.3333334f, 1f, layer + 1E-07f, side);
            }
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.LogOnce($"[Childhood] A child is drawn at the usual height: {ex.Message}", LogLevel.Warn);
            return true;
        }
    }
}
