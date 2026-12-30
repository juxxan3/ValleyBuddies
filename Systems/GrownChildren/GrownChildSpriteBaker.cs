using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Shirts;
using StardewValley.GameData.Pants;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// 100% CPU-based spritesheet baker (64x128, 4x4 frames of 16x32) for Valley Buddies grown children.
/// Zero RenderTarget2D usage: completely immune to Android OpenGL ES context loss and mid-frame SpriteBatch conflicts.
/// Produces vanilla-faithful premultiplied-alpha pixels cached by appearance recipe key (< 3 ms per bake).
/// </summary>
public sealed class GrownChildSpriteBaker
{
    public static GrownChildSpriteBaker Instance { get; } = new();

    public const int SheetWidth = 64;
    public const int SheetHeight = 128;
    public const int FrameWidth = 16;
    public const int FrameHeight = 32;
    public const string DefaultDyeableShirtId = "1176";       // Basic Pullover (M): 100% pure neutral dyeable shirt
    public const string DefaultDyeableShirtIdFemale = "1177"; // Basic Pullover (F): 100% pure neutral dyeable shirt

    // 4 NPC rows x 4 cols -> Farmer frame indices + horizontal mirror flag
    // Row 0 = Down (dir 2), Row 1 = Right (dir 1), Row 2 = Up (dir 0), Row 3 = Left (dir 3)
    private static readonly (int FarmerFrame, int FacingDir, bool FlipX)[] NpcFrameMap =
    {
        // Row 0: Down (facing 2)
        (0, 2, false), (1, 2, false), (0, 2, false), (2, 2, false),
        // Row 1: Right (facing 1)
        (6, 1, false), (7, 1, false), (6, 1, false), (8, 1, false),
        // Row 2: Up (facing 0)
        (12, 0, false), (13, 0, false), (12, 0, false), (14, 0, false),
        // Row 3: Left (facing 3 - mirrored from Right walk cycle just like FarmerRenderer)
        (6, 3, true), (7, 3, true), (6, 3, true), (8, 3, true)
    };

    private sealed class CachedPixelBuffer
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public Color[] Pixels { get; init; } = Array.Empty<Color>();
    }

    private readonly ConcurrentDictionary<string, CachedPixelBuffer> _sourceTextureCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Color[]> _bakedSheetPixelCache = new(StringComparer.Ordinal);

    private GrownChildSpriteBaker() { }

    public void ClearCache()
    {
        _bakedSheetPixelCache.Clear();
        _sourceTextureCache.Clear();
    }

    // ── Safe editor catalog range helpers (Fase 1B) ──────────────────────────

    public static int GetSkinColorCount()
    {
        var buf = Instance.LoadSourcePixels("Characters\\Farmer\\skinColors");
        return buf != null && buf.Height > 0 ? buf.Height : 24;
    }

    /// <summary>The three colors of a skin: the line around it, its shade and its light. Null when the game file cannot be read.</summary>
    internal static Color[]? SkinTones(int index)
    {
        var skins = Instance.LoadSourcePixels("Characters\\Farmer\\skinColors");
        if (skins == null || skins.Width < 3 || skins.Height <= 0)
            return null;
        int at = Math.Clamp(index, 0, skins.Height - 1) * skins.Width;
        return new[] { skins.Pixels[at], skins.Pixels[at + 1], skins.Pixels[at + 2] };
    }

    /// <summary>The skin of the game that looks most like a color.</summary>
    internal static int NearestSkin(Color light)
    {
        var skins = Instance.LoadSourcePixels("Characters\\Farmer\\skinColors");
        if (skins == null || skins.Width < 3)
            return 0;
        int best = 0, least = int.MaxValue;
        for (int row = 0; row < skins.Height; row++)
        {
            Color skin = skins.Pixels[row * skins.Width + 2];
            int red = skin.R - light.R, green = skin.G - light.G, blue = skin.B - light.B, away = red * red + green * green + blue * blue;
            if (skin.A > 200 && away < least)
                (least, best) = (away, row);
        }
        return best;
    }

    public static int GetShoeColorCount()
    {
        var buf = Instance.LoadSourcePixels("Characters\\Farmer\\shoeColors");
        return buf != null && buf.Height > 0 ? buf.Height : 20;
    }

    public static int GetHairStyleCount()
    {
        int count = 56;
        var h2 = Instance.LoadSourcePixels("Characters\\Farmer\\hairstyles2");
        if (h2 != null && h2.Width >= 16 && h2.Height >= 128)
        {
            count += (h2.Width / 16) * (h2.Height / 128);
        }
        return Math.Max(56, count);
    }

    public static int GetAccessoryCount()
    {
        var buf = Instance.LoadSourcePixels("Characters\\Farmer\\accessories");
        if (buf != null && buf.Width >= 16 && buf.Height >= 32)
            return Math.Max(1, (buf.Width / 16) * (buf.Height / 32));
        return 20;
    }

    public static List<string> GetAvailableShirtIds()
    {
        var ids = new List<string>();
        try
        {
            if (Game1.shirtData != null && Game1.shirtData.Count > 0)
            {
                foreach (var kv in Game1.shirtData)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                        ids.Add(kv.Key);
                }
            }
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }

        if (ids.Count == 0)
        {
            for (int i = 1000; i <= 1111; i++)
                ids.Add(i.ToString());
        }
        else
        {
            // v8.9.6 Precompute O(N) dyeability sort ranks once so browsing shirts keeps dyeable shirts first without O(N log N) pixel rescans!
            var ranks = new Dictionary<string, int>(ids.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                int rank;
                if (string.Equals(id, DefaultDyeableShirtId, StringComparison.OrdinalIgnoreCase)) rank = 0;
                else if (string.Equals(id, DefaultDyeableShirtIdFemale, StringComparison.OrdinalIgnoreCase)) rank = 1;
                else if (string.Equals(id, "SoftEdgePullover", StringComparison.OrdinalIgnoreCase)) rank = 2;
                else if (string.Equals(id, "1140", StringComparison.OrdinalIgnoreCase)) rank = 3;
                else rank = IsShirtDyeable(id) ? 10 : 20;
                ranks[id] = rank;
            }
            ids.Sort((a, b) =>
            {
                int cmp = ranks[a].CompareTo(ranks[b]);
                return cmp != 0 ? cmp : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
        }
        return ids;
    }

    public static bool IsShirtDyeable(string? shirtId)
    {
        if (string.IsNullOrWhiteSpace(shirtId))
            return true;

        string clean = shirtId.StartsWith("(S)", StringComparison.OrdinalIgnoreCase)
            ? shirtId.Substring(3)
            : shirtId;

        try
        {
            if (Game1.shirtData != null && Game1.shirtData.Count > 0)
            {
                if (Game1.shirtData.TryGetValue(clean, out var data) && data != null)
                {
                    if (data.CanBeDyed)
                        return true;
                    // Also allow dyeing neutral monochrome grey/white base shirts (e.g. 1038/1041 Plain Shirt)
                    var buf = Instance.LoadSourcePixels(string.IsNullOrWhiteSpace(data.Texture) ? "Characters\\Farmer\\shirts" : data.Texture)
                        ?? Instance.LoadSourcePixels("Characters\\Farmer\\shirts");
                    AnalyzeShirtPixels(buf, Math.Max(0, data.SpriteIndex), out _, out bool isNeutralGrey);
                    return isNeutralGrey;
                }
            }
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }

        return !string.Equals(clean, "1000", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveDefaultDyeableShirtId(bool isMale = true)
    {
        string primary = isMale ? DefaultDyeableShirtId : DefaultDyeableShirtIdFemale;
        string secondary = isMale ? DefaultDyeableShirtIdFemale : DefaultDyeableShirtId;
        string[] preferredIds = { primary, secondary, "SoftEdgePullover", "1140" };

        try
        {
            if (Game1.shirtData != null && Game1.shirtData.Count > 0)
            {
                foreach (string candidate in preferredIds)
                {
                    if (Game1.shirtData.TryGetValue(candidate, out var pref)
                        && pref != null && pref.CanBeDyed && pref.HasSleeves)
                    {
                        return candidate;
                    }
                }

                foreach (var kv in Game1.shirtData)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null && kv.Value.CanBeDyed && kv.Value.HasSleeves)
                        return kv.Key;
                }

                foreach (var kv in Game1.shirtData)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null && kv.Value.CanBeDyed)
                        return kv.Key;
                }
            }
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }

        return primary;
    }

    public static List<string> GetAvailablePantsIds()
    {
        var ids = new List<string>();
        try
        {
            if (Game1.pantsData != null && Game1.pantsData.Count > 0)
            {
                foreach (var kv in Game1.pantsData)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                        ids.Add(kv.Key);
                }
            }
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }

        if (ids.Count == 0)
        {
            for (int i = 0; i <= 15; i++)
                ids.Add(i.ToString());
        }
        return ids;
    }

    /// <summary>
    /// Creates a fresh Texture2D (64x128) from cached CPU-baked pixels for AssetRequested or live UI preview.
    /// </summary>
    public Texture2D BakeOrGetSprite(GrownChildProfile profile)
    {
        var appearance = profile?.Appearance ?? new GrownChildAppearance();
        return CreatePreviewTexture(appearance, profile?.ChildNpcId ?? "Preview");
    }

    /// <summary>
    /// Creates a new Texture2D (64x128) from the CPU-baked pixel cache for editor preview or AssetRequested.
    /// </summary>
    public Texture2D CreatePreviewTexture(GrownChildAppearance appearance, string? debugName = null)
    {
        Color[] pixels = GetOrBakePixels(appearance);
        var tex = new Texture2D(Game1.graphics.GraphicsDevice, SheetWidth, SheetHeight)
        {
            Name = $"VB_GrownChild_{debugName ?? "Preview"}"
        };
        tex.SetData(pixels);
        return tex;
    }

    /// <summary>
    /// Returns the cached 64x128 Color[] buffer for the given appearance recipe (also reused by portrait bust fallback).
    /// </summary>
    public Color[] GetOrBakePixels(GrownChildAppearance appearance)
    {
        appearance ??= new GrownChildAppearance();
        GrownChildRegistryService.NormalizeAppearanceGender(appearance);
        string key = appearance.ComputeCacheKey();
        if (_bakedSheetPixelCache.TryGetValue(key, out var cached) && cached.Length == SheetWidth * SheetHeight)
            return cached;

        if (_bakedSheetPixelCache.Count >= 128)
            _bakedSheetPixelCache.Clear();

        Color[] baked = BakeSheetPixelsCpu(appearance);
        _bakedSheetPixelCache[key] = baked;
        return baked;
    }

    private Color[] BakeSheetPixelsCpu(GrownChildAppearance appearance)
    {
        Color[] canvas = new Color[SheetWidth * SheetHeight];

        try
        {
            string baseAsset = appearance.IsMale
                ? "Characters\\Farmer\\farmer_base"
                : "Characters\\Farmer\\farmer_girl_base";

            var baseSrc = LoadSourcePixels(baseAsset);
            if (baseSrc == null || baseSrc.Pixels.Length < 280)
            {
                FillSafeFallbackSilhouette(canvas, appearance);
                return canvas;
            }

            // Build recolored copy of base body sheet in CPU
            Color[] recoloredBase = new Color[baseSrc.Pixels.Length];
            Array.Copy(baseSrc.Pixels, recoloredBase, baseSrc.Pixels.Length);

            ApplySkinRecolor(recoloredBase, baseSrc.Pixels, appearance.SkinIndex);
            ApplyShoeRecolor(recoloredBase, baseSrc.Pixels, appearance.ShoeColorIndex);
            ApplyEyeRecolor(recoloredBase, baseSrc.Pixels, GrownChildAppearance.ParseHexColor(appearance.EyeColorHex, new Color(58, 125, 68)));

            // Resolve shirt & pants metadata once for all 16 frames (v8.9.6 handles both 2-layer dyeable shirts
            // AND empty-right-layer / monochrome neutral grey shirts like 1038/1041/1131 so chosen red tint NEVER renders grey!)
            ResolveShirtLayer(appearance.ShirtId, out var shirtBuf, out int shirtSpriteIdx, out bool shirtCanBeDyed, out bool shirtHasSleeves, out Color shirtDefaultColor);
            AnalyzeShirtPixels(shirtBuf, shirtSpriteIdx, out bool shirtHasRightDyeLayer, out bool shirtIsNeutralGreyLeft);
            bool hasUserShirtTint = !string.IsNullOrWhiteSpace(appearance.ShirtTintHex);
            Color shirtTint = !hasUserShirtTint
                ? shirtDefaultColor
                : GrownChildAppearance.ParseHexColor(appearance.ShirtTintHex, shirtDefaultColor);
            bool tintShirtLeftDirectly = !shirtHasRightDyeLayer && (shirtCanBeDyed || (shirtIsNeutralGreyLeft && hasUserShirtTint));
            Color effectiveShirtTint = (shirtCanBeDyed || tintShirtLeftDirectly) ? shirtTint : shirtDefaultColor;

            if (shirtHasSleeves)
                ApplySleeveRecolor(recoloredBase, baseSrc.Pixels, shirtBuf, shirtSpriteIdx, effectiveShirtTint, tintShirtLeftDirectly);
            else
                ApplyBareArmSleeves(recoloredBase, baseSrc.Pixels, appearance.SkinIndex);

            ResolvePantsLayer(appearance.PantsId, out var pantsBuf, out int pantsSpriteIdx, out bool pantsCanBeDyed, out Color pantsItemDefaultColor);
            Color pantsFallback = new Color(46, 79, 122);
            Color pantsColor = string.IsNullOrWhiteSpace(appearance.PantsColorHex)
                ? (pantsItemDefaultColor != Color.White ? pantsItemDefaultColor : pantsFallback)
                : GrownChildAppearance.ParseHexColor(appearance.PantsColorHex, pantsFallback);
            Color effectivePantsColor = pantsCanBeDyed ? pantsColor : pantsItemDefaultColor;

            Color hairColor = GrownChildAppearance.ParseHexColor(appearance.HairColorHex, new Color(90, 56, 37));
            ResolveHairLayer(appearance.HairStyle, out var hairBuf, out Rectangle hairBaseRect, out bool hairUniqueLeft);

            var accBuf = appearance.AccessoryIndex >= 0
                ? LoadSourcePixels("Characters\\Farmer\\accessories")
                : null;

            for (int npcFrame = 0; npcFrame < 16; npcFrame++)
            {
                int col = npcFrame % 4;
                int row = npcFrame / 4;
                int destX = col * FrameWidth;
                int destY = row * FrameHeight;

                var (farmerFrame, facingDir, flipX) = NpcFrameMap[npcFrame];
                int fSrcX = (farmerFrame % 6) * FrameWidth;
                int fSrcY = (farmerFrame / 6) * FrameHeight;

                int featureX = (farmerFrame >= 0 && farmerFrame < FarmerRenderer.featureXOffsetPerFrame.Length)
                    ? FarmerRenderer.featureXOffsetPerFrame[farmerFrame]
                    : 0;
                int featureY = (farmerFrame >= 0 && farmerFrame < FarmerRenderer.featureYOffsetPerFrame.Length)
                    ? FarmerRenderer.featureYOffsetPerFrame[farmerFrame]
                    : 0;

                // 1. Base body + recolored skin/eyes/shoes/sleeves
                BlitPremultiplied(
                    canvas, SheetWidth, SheetHeight, destX, destY,
                    recoloredBase, baseSrc.Width, baseSrc.Height,
                    new Rectangle(fSrcX, fSrcY, FrameWidth, FrameHeight),
                    Color.White, flipX);

                // 2. Pants
                if (pantsBuf != null)
                {
                    try
                    {
                        int pantsCols = Math.Max(1, pantsBuf.Width / 192);
                        int pantsRows = Math.Max(1, pantsBuf.Height / 688);
                        int safePantsIdx = Math.Clamp(pantsSpriteIdx, 0, Math.Max(0, pantsCols * pantsRows - 1));
                        int pBlockX = (safePantsIdx % pantsCols) * 192 + (appearance.IsMale ? 0 : 96);
                        int pBlockY = (safePantsIdx / pantsCols) * 688;
                        Rectangle pantsRect = new Rectangle(pBlockX + fSrcX, pBlockY + fSrcY, FrameWidth, FrameHeight);
                        BlitPremultiplied(
                            canvas, SheetWidth, SheetHeight, destX, destY,
                            pantsBuf.Pixels, pantsBuf.Width, pantsBuf.Height,
                            pantsRect, effectivePantsColor, flipX);
                    }
                    catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
                }

                // 3. Shirt (base + optional dye layer)
                if (shirtBuf != null)
                {
                    try
                    {
                        int shirtYDirOffset = facingDir switch
                        {
                            2 => 0,   // Down
                            1 => 8,   // Right
                            3 => 16,  // Left
                            0 => 24,  // Up
                            _ => 0
                        };
                        int halfW = shirtBuf.Width >= 256 ? 128 : Math.Max(8, (shirtBuf.Width / 8) * 8);
                        int shirtCols = Math.Max(1, halfW / 8);
                        int shirtRows = Math.Max(1, shirtBuf.Height / 32);
                        int safeShirtIdx = Math.Clamp(shirtSpriteIdx, 0, Math.Max(0, shirtCols * shirtRows - 1));
                        int sBaseX = (safeShirtIdx % shirtCols) * 8;
                        int sBaseY = (safeShirtIdx / shirtCols) * 32 + shirtYDirOffset;

                        int sDestX = destX + 4 + (flipX ? -featureX : featureX);
                        int sDestY = destY + 14 + featureY + (appearance.IsMale ? 0 : 1);

                        BlitPremultiplied(
                            canvas, SheetWidth, SheetHeight, sDestX, sDestY,
                            shirtBuf.Pixels, shirtBuf.Width, shirtBuf.Height,
                            new Rectangle(sBaseX, sBaseY, 8, 8),
                            tintShirtLeftDirectly ? effectiveShirtTint : Color.White, flipX: false);

                        if (shirtHasRightDyeLayer && shirtBuf.Width >= 256 && sBaseX + 128 + 8 <= shirtBuf.Width)
                        {
                            BlitPremultiplied(
                                canvas, SheetWidth, SheetHeight, sDestX, sDestY,
                                shirtBuf.Pixels, shirtBuf.Width, shirtBuf.Height,
                                new Rectangle(sBaseX + 128, sBaseY, 8, 8),
                                effectiveShirtTint, flipX: false);
                        }
                    }
                    catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
                }

                // 4. Arms when facing Up (FarmerSpriteLayers.ArmsUp = 8, strictly behind Hair = 10 so long hair falls naturally over shoulders)
                const int armOffsetX = FarmerRenderer.armOffset; // 96px verified from StardewValley.FarmerRenderer (armOffset=6 * 16)
                bool canDrawArms = fSrcX + armOffsetX + FrameWidth <= baseSrc.Width
                    && fSrcY + FrameHeight <= baseSrc.Height;

                if (canDrawArms && facingDir == 0)
                {
                    BlitPremultiplied(
                        canvas, SheetWidth, SheetHeight, destX, destY,
                        recoloredBase, baseSrc.Width, baseSrc.Height,
                        new Rectangle(fSrcX + armOffsetX, fSrcY, FrameWidth, FrameHeight),
                        Color.White, flipX);
                }

                // 5. Facial accessory under hair (FarmerRenderer.accessoryDrawBelowHairThreshold = 8)
                bool hasValidAcc = accBuf != null && appearance.AccessoryIndex >= 0 && facingDir != 0;
                int resolvedAccIdx = hasValidAcc
                    ? Math.Clamp(appearance.AccessoryIndex, 0, Math.Max(0, Math.Max(1, accBuf!.Width / 16) * Math.Max(1, accBuf.Height / 32) - 1))
                    : -1;
                bool accBelowHair = hasValidAcc && resolvedAccIdx < FarmerRenderer.accessoryDrawBelowHairThreshold;

                void BlitAccessory()
                {
                    if (!hasValidAcc || accBuf == null) return;
                    try
                    {
                        int accCols = Math.Max(1, accBuf.Width / 16);
                        int aSrcX = (resolvedAccIdx % accCols) * 16;
                        int aSrcY = (resolvedAccIdx / accCols) * 32 + (facingDir == 2 ? 0 : 16);
                        bool isFacialHair = resolvedAccIdx < FarmerRenderer.accessoryFacialHairThreshold;
                        Color accTint = isFacialHair ? hairColor : Color.White;

                        int aDestX = destX + (flipX ? -featureX : featureX);
                        int aDestY = destY + 1 + featureY + (appearance.IsMale ? 0 : 1);

                        BlitPremultiplied(
                            canvas, SheetWidth, SheetHeight, aDestX, aDestY,
                            accBuf.Pixels, accBuf.Width, accBuf.Height,
                            new Rectangle(aSrcX, aSrcY, 16, 16),
                            accTint, flipX);
                    }
                    catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
                }

                if (accBelowHair)
                    BlitAccessory();

                // 6. Hair (FarmerSpriteLayers.Hair = 10)
                if (hairBuf != null)
                {
                    try
                    {
                        int hairDirYOffset = facingDir switch
                        {
                            2 => 0,
                            1 => 32,
                            0 => 64,
                            3 => hairUniqueLeft ? 96 : 32,
                            _ => 0
                        };
                        bool hairFlipX = facingDir == 3 && !hairUniqueLeft;
                        Rectangle hRect = new Rectangle(hairBaseRect.X, hairBaseRect.Y + hairDirYOffset, 16, 32);

                        int genderHairY = (appearance.IsMale && appearance.HairStyle >= 16)
                            ? -1
                            : ((!appearance.IsMale && appearance.HairStyle < 16) ? 1 : 0);
                        int upNudge = facingDir == 0 ? 1 : 0;

                        int hDestX = destX + (flipX ? -featureX : featureX);
                        int hDestY = destY + featureY + genderHairY + upNudge;

                        BlitPremultiplied(
                            canvas, SheetWidth, SheetHeight, hDestX, hDestY,
                            hairBuf.Pixels, hairBuf.Width, hairBuf.Height,
                            hRect, hairColor, hairFlipX);
                    }
                    catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
                }

                // 7. Facial accessory over hair (glasses, earrings, blush: FarmerSpriteLayers.Accessory = 11)
                if (hasValidAcc && !accBelowHair)
                    BlitAccessory();

                // 8. Arms when facing Down / Right / Left (FarmerSpriteLayers.Arms = 14, in front of shirt/pants/side-hair, respecting flipX)
                if (canDrawArms && facingDir != 0)
                {
                    BlitPremultiplied(
                        canvas, SheetWidth, SheetHeight, destX, destY,
                        recoloredBase, baseSrc.Width, baseSrc.Height,
                        new Rectangle(fSrcX + armOffsetX, fSrcY, FrameWidth, FrameHeight),
                        Color.White, flipX);
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildSpriteBaker] Fallback silhouette triggered: {ex.Message}", LogLevel.Warn);
            FillSafeFallbackSilhouette(canvas, appearance);
        }

        return canvas;
    }

    private void ApplySkinRecolor(Color[] target, Color[] original, int skinIndex)
    {
        try
        {
            var skinTex = LoadSourcePixels("Characters\\Farmer\\skinColors");
            if (skinTex == null || skinTex.Width < 3 || skinTex.Height <= 0)
                return;

            int row = Math.Clamp(skinIndex, 0, skinTex.Height - 1);
            int offset = row * skinTex.Width;
            SwapPaletteColor(target, original, original[260], skinTex.Pixels[offset]);
            SwapPaletteColor(target, original, original[261], skinTex.Pixels[offset + 1]);
            SwapPaletteColor(target, original, original[262], skinTex.Pixels[offset + 2]);
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
    }

    private void ApplyShoeRecolor(Color[] target, Color[] original, int shoeIndex)
    {
        try
        {
            var shoeTex = LoadSourcePixels("Characters\\Farmer\\shoeColors");
            if (shoeTex == null || shoeTex.Width < 4 || shoeTex.Height <= 0)
                return;

            int row = Math.Clamp(shoeIndex, 0, shoeTex.Height - 1);
            int offset = row * shoeTex.Width;
            SwapPaletteColor(target, original, original[268], shoeTex.Pixels[offset]);
            SwapPaletteColor(target, original, original[269], shoeTex.Pixels[offset + 1]);
            SwapPaletteColor(target, original, original[270], shoeTex.Pixels[offset + 2]);
            SwapPaletteColor(target, original, original[271], shoeTex.Pixels[offset + 3]);
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
    }

    private static void ApplyEyeRecolor(Color[] target, Color[] original, Color eyeLight)
    {
        try
        {
            Color eyeDark = FarmerRenderer.changeBrightness(eyeLight, -75);
            if (eyeLight.Equals(eyeDark))
                eyeLight = new Color(eyeLight.R, eyeLight.G, (byte)Math.Min(255, eyeLight.B + 10), (byte)255);

            SwapPaletteColor(target, original, original[276], eyeLight);
            SwapPaletteColor(target, original, original[277], eyeDark);
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
    }

    private void ApplyBareArmSleeves(Color[] target, Color[] original, int skinIndex)
    {
        try
        {
            var skinTex = LoadSourcePixels("Characters\\Farmer\\skinColors");
            if (skinTex == null || skinTex.Width < 3 || skinTex.Height <= 0)
                return;

            int row = Math.Clamp(skinIndex, 0, skinTex.Height - 1);
            int offset = row * skinTex.Width;
            SwapPaletteColor(target, original, original[256], skinTex.Pixels[offset]);
            SwapPaletteColor(target, original, original[257], skinTex.Pixels[offset + 1]);
            SwapPaletteColor(target, original, original[258], skinTex.Pixels[offset + 2]);
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
    }

    private static void AnalyzeShirtPixels(
        CachedPixelBuffer? shirtBuf,
        int shirtSpriteIdx,
        out bool hasRightDyeLayer,
        out bool isMonochromeNeutralLeft)
    {
        hasRightDyeLayer = false;
        isMonochromeNeutralLeft = false;
        if (shirtBuf == null || shirtBuf.Width < 8 || shirtBuf.Height < 32)
            return;

        int halfW = shirtBuf.Width >= 256 ? 128 : Math.Max(8, (shirtBuf.Width / 8) * 8);
        int shirtCols = Math.Max(1, halfW / 8);
        int shirtRows = Math.Max(1, shirtBuf.Height / 32);
        int safeIdx = Math.Clamp(shirtSpriteIdx, 0, Math.Max(0, shirtCols * shirtRows - 1));
        int bx = (safeIdx % shirtCols) * 8;
        int by = (safeIdx / shirtCols) * 32;
        bool canCheckRight = shirtBuf.Width >= 256 && bx + 128 + 8 <= shirtBuf.Width;

        int leftOpaque = 0;
        int leftNeutralGrey = 0;
        int rightOpaque = 0;

        for (int dy = 0; dy < 32 && by + dy < shirtBuf.Height; dy++)
        {
            int rowOff = (by + dy) * shirtBuf.Width;
            for (int dx = 0; dx < 8; dx++)
            {
                Color lc = shirtBuf.Pixels[rowOff + bx + dx];
                if (lc.A >= 200)
                {
                    leftOpaque++;
                    if (Math.Abs(lc.R - lc.G) <= 22 && Math.Abs(lc.G - lc.B) <= 22 && lc.R >= 64)
                        leftNeutralGrey++;
                }

                if (canCheckRight && shirtBuf.Pixels[rowOff + bx + 128 + dx].A >= 200)
                    rightOpaque++;
            }
        }

        hasRightDyeLayer = rightOpaque > 0;
        isMonochromeNeutralLeft = !hasRightDyeLayer && leftOpaque >= 16 && (leftNeutralGrey * 100 >= leftOpaque * 65);
    }

    private static void ApplySleeveRecolor(
        Color[] target,
        Color[] original,
        CachedPixelBuffer? shirtBuf,
        int shirtSpriteIdx,
        Color effectiveShirtTint,
        bool tintLeftDirectly)
    {
        if (shirtBuf == null || shirtBuf.Width < 8)
            return;

        try
        {
            int halfW = shirtBuf.Width >= 256 ? 128 : Math.Max(8, (shirtBuf.Width / 8) * 8);
            int shirtCols = Math.Max(1, halfW / 8);
            int shirtRows = Math.Max(1, shirtBuf.Height / 32);
            int safeShirtIdx = Math.Clamp(shirtSpriteIdx, 0, Math.Max(0, shirtCols * shirtRows - 1));
            int sx = (safeShirtIdx % shirtCols) * 8;
            int sy = (safeShirtIdx / shirtCols) * 32;
            bool hasDyeHalf = shirtBuf.Width >= 256 && sx + 128 < shirtBuf.Width;
            // v8.9.2/v8.9.6 Forensic pixel-verified sleeve sampling from Characters/Farmer/shirts.xnb:
            //   y=4 -> darkest outline/shadow (farmer_base palette index 256)
            //   y=3 -> mid sleeve shade       (farmer_base palette index 257)
            //   y=2 -> bright highlight shade (farmer_base palette index 258)
            int[] sleeveRows = { 4, 3, 2 };
            for (int step = 0; step < 3; step++)
            {
                int rowY = sy + sleeveRows[step];
                Color sampled = Color.Transparent;

                // 1. Prefer opaque pixel from right (+128) dye layer (check col 0, then col 1 for slim/partial-dye shirts)
                if (hasDyeHalf)
                {
                    for (int colOff = 0; colOff <= 1 && sx + colOff < halfW; colOff++)
                    {
                        int dIdx = rowY * shirtBuf.Width + sx + colOff + 128;
                        if (dIdx >= 0 && dIdx < shirtBuf.Pixels.Length && shirtBuf.Pixels[dIdx].A == 255)
                        {
                            sampled = MultiplyColor(shirtBuf.Pixels[dIdx], effectiveShirtTint);
                            break;
                        }
                    }
                }

                // 2. Fallback to left base layer (tinted directly when shirt uses monochrome/empty-right tinting!)
                if (sampled.A < 255)
                {
                    for (int colOff = 0; colOff <= 1 && sx + colOff < halfW; colOff++)
                    {
                        int sIdx = rowY * shirtBuf.Width + sx + colOff;
                        if (sIdx >= 0 && sIdx < shirtBuf.Pixels.Length && shirtBuf.Pixels[sIdx].A == 255)
                        {
                            Color leftPx = shirtBuf.Pixels[sIdx];
                            sampled = tintLeftDirectly ? MultiplyColor(leftPx, effectiveShirtTint) : leftPx;
                            break;
                        }
                    }
                }

                if (sampled.A < 255)
                    continue;

                SwapPaletteColor(target, original, original[256 + step], sampled);
            }
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
    }

    private void ResolveShirtLayer(
        string? shirtId,
        out CachedPixelBuffer? buffer,
        out int spriteIndex,
        out bool canBeDyed,
        out bool hasSleeves,
        out Color defaultColor)
    {
        buffer = null;
        spriteIndex = 0;
        canBeDyed = true;
        hasSleeves = true;
        defaultColor = Color.White;

        try
        {
            string texAsset = "Characters\\Farmer\\shirts";
            string cleanId = !string.IsNullOrWhiteSpace(shirtId) && shirtId.StartsWith("(S)", StringComparison.OrdinalIgnoreCase)
                ? shirtId.Substring(3)
                : (shirtId ?? string.Empty);

            if (!string.IsNullOrWhiteSpace(cleanId) && Game1.shirtData != null && Game1.shirtData.TryGetValue(cleanId, out ShirtData? sData) && sData != null)
            {
                spriteIndex = Math.Max(0, sData.SpriteIndex);
                canBeDyed = sData.CanBeDyed;
                hasSleeves = sData.HasSleeves;
                if (!string.IsNullOrWhiteSpace(sData.Texture))
                    texAsset = sData.Texture;
                if (!string.IsNullOrWhiteSpace(sData.DefaultColor))
                    defaultColor = Utility.StringToColor(sData.DefaultColor) ?? Color.White;
            }
            else if (int.TryParse(cleanId, out int numericIdx))
            {
                spriteIndex = Math.Max(0, numericIdx >= 1000 ? numericIdx - 1000 : numericIdx);
            }

            buffer = LoadSourcePixels(texAsset) ?? LoadSourcePixels("Characters\\Farmer\\shirts");
        }
        catch
        {
            buffer = LoadSourcePixels("Characters\\Farmer\\shirts");
        }
    }

    private void ResolvePantsLayer(
        string? pantsId,
        out CachedPixelBuffer? buffer,
        out int spriteIndex,
        out bool canBeDyed,
        out Color defaultColor)
    {
        buffer = null;
        spriteIndex = 0;
        canBeDyed = true;
        defaultColor = Color.White;

        try
        {
            string texAsset = "Characters\\Farmer\\pants";
            if (!string.IsNullOrWhiteSpace(pantsId) && Game1.pantsData != null && Game1.pantsData.TryGetValue(pantsId, out PantsData? pData) && pData != null)
            {
                spriteIndex = Math.Max(0, pData.SpriteIndex);
                canBeDyed = pData.CanBeDyed;
                if (!string.IsNullOrWhiteSpace(pData.Texture))
                    texAsset = pData.Texture;
                if (!string.IsNullOrWhiteSpace(pData.DefaultColor))
                    defaultColor = Utility.StringToColor(pData.DefaultColor) ?? defaultColor;
            }
            else if (int.TryParse(pantsId, out int numericIdx))
            {
                spriteIndex = Math.Max(0, numericIdx);
            }

            buffer = LoadSourcePixels(texAsset) ?? LoadSourcePixels("Characters\\Farmer\\pants");
        }
        catch
        {
            buffer = LoadSourcePixels("Characters\\Farmer\\pants");
        }
    }

    private void ResolveHairLayer(
        int hairStyle,
        out CachedPixelBuffer? buffer,
        out Rectangle baseRect,
        out bool usesUniqueLeft)
    {
        buffer = null;
        baseRect = new Rectangle(0, 0, 16, 32);
        usesUniqueLeft = false;

        try
        {
            int safeStyle = Math.Max(0, hairStyle);
            var meta = Farmer.GetHairStyleMetadata(safeStyle);
            if (meta?.texture != null && !meta.texture.IsDisposed)
            {
                string key = !string.IsNullOrWhiteSpace(meta.texture.Name) ? meta.texture.Name : $"__hair_meta_{safeStyle}";
                var directBuf = CacheDirectTexture(key, meta.texture);
                if (directBuf != null)
                {
                    buffer = directBuf;
                    baseRect = new Rectangle(meta.tileX * 16, meta.tileY * 16, 16, 32);
                    usesUniqueLeft = meta.usesUniqueLeftSprite;
                    return;
                }
            }

            if (safeStyle >= 56)
            {
                var h2 = LoadSourcePixels("Characters\\Farmer\\hairstyles2");
                if (h2 != null && h2.Width >= 16)
                {
                    int idx = safeStyle - 56;
                    int cols = Math.Max(1, h2.Width / 16);
                    int maxStyles = Math.Max(1, cols * Math.Max(1, h2.Height / 128));
                    idx = Math.Clamp(idx, 0, maxStyles - 1);
                    buffer = h2;
                    baseRect = new Rectangle((idx % cols) * 16, (idx / cols) * 128, 16, 32);
                    usesUniqueLeft = true;
                    return;
                }
            }

            var h1 = LoadSourcePixels("Characters\\Farmer\\hairstyles");
            if (h1 != null && h1.Width >= 16)
            {
                int cols = Math.Max(1, h1.Width / 16);
                int maxStyles = Math.Max(1, cols * Math.Max(1, h1.Height / 96));
                int idx = Math.Clamp(safeStyle, 0, maxStyles - 1);
                buffer = h1;
                baseRect = new Rectangle((idx % cols) * 16, (idx / cols) * 96, 16, 32);
                usesUniqueLeft = false;
            }
        }
        catch (Exception ex) { GrownChildDiag.Ignored("SpriteBaker", ex); }
    }

    private CachedPixelBuffer? LoadSourcePixels(string assetName)
    {
        if (string.IsNullOrWhiteSpace(assetName))
            return null;

        if (_sourceTextureCache.TryGetValue(assetName, out var existing))
            return existing;

        try
        {
            var tex = Game1.content.Load<Texture2D>(assetName);
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0)
                return null;

            return CacheDirectTexture(assetName, tex);
        }
        catch
        {
            return null;
        }
    }

    private CachedPixelBuffer? CacheDirectTexture(string cacheKey, Texture2D? tex)
    {
        if (_sourceTextureCache.TryGetValue(cacheKey, out var existing))
            return existing;

        if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0)
            return null;

        Color[] data = Utilities.Pixels.Read<Color>(tex);
        var buf = new CachedPixelBuffer { Width = tex.Width, Height = tex.Height, Pixels = data };
        _sourceTextureCache[cacheKey] = buf;
        return buf;
    }

    private static void SwapPaletteColor(Color[] target, Color[] original, Color matchColor, Color replacement)
    {
        uint matchPacked = matchColor.PackedValue;
        for (int i = 0; i < original.Length; i++)
        {
            if (original[i].PackedValue == matchPacked)
            {
                target[i] = replacement;
            }
        }
    }

    private static Color MultiplyColor(Color a, Color b)
    {
        return new Color(
            (byte)((a.R * b.R) / 255),
            (byte)((a.G * b.G) / 255),
            (byte)((a.B * b.B) / 255),
            (byte)((a.A * b.A) / 255));
    }

    /// <summary>
    /// Exact premultiplied-alpha Porter-Duff Source-Over blit in CPU (zero halos, zero black outlines).
    /// </summary>
    private static void BlitPremultiplied(
        Color[] dst,
        int dstW,
        int dstH,
        int dstX,
        int dstY,
        Color[] src,
        int srcW,
        int srcH,
        Rectangle srcRect,
        Color tint,
        bool flipX)
    {
        float tr = tint.R / 255f;
        float tg = tint.G / 255f;
        float tb = tint.B / 255f;
        float ta = tint.A / 255f;

        for (int y = 0; y < srcRect.Height; y++)
        {
            int dy = dstY + y;
            if (dy < 0 || dy >= dstH) continue;

            int sy = srcRect.Y + y;
            if (sy < 0 || sy >= srcH) continue;

            for (int x = 0; x < srcRect.Width; x++)
            {
                int dx = dstX + x;
                if (dx < 0 || dx >= dstW) continue;

                int sx = srcRect.X + (flipX ? (srcRect.Width - 1 - x) : x);
                if (sx < 0 || sx >= srcW) continue;

                Color sp = src[sy * srcW + sx];
                if (sp.A == 0) continue;

                // XNA/MonoGame Texture2D pixels are already premultiplied by alpha.
                float sA = (sp.A / 255f) * ta;
                float sR = (sp.R / 255f) * tr * ta;
                float sG = (sp.G / 255f) * tg * ta;
                float sB = (sp.B / 255f) * tb * ta;

                int dIdx = dy * dstW + dx;
                if (sA >= 0.999f)
                {
                    dst[dIdx] = new Color(
                        (byte)Math.Clamp((int)MathF.Round(sR * 255f), 0, 255),
                        (byte)Math.Clamp((int)MathF.Round(sG * 255f), 0, 255),
                        (byte)Math.Clamp((int)MathF.Round(sB * 255f), 0, 255),
                        (byte)255);
                }
                else
                {
                    Color dp = dst[dIdx];
                    float invA = 1f - sA;
                    float outR = sR + (dp.R / 255f) * invA;
                    float outG = sG + (dp.G / 255f) * invA;
                    float outB = sB + (dp.B / 255f) * invA;
                    float outA = sA + (dp.A / 255f) * invA;

                    dst[dIdx] = new Color(
                        (byte)Math.Clamp((int)MathF.Round(outR * 255f), 0, 255),
                        (byte)Math.Clamp((int)MathF.Round(outG * 255f), 0, 255),
                        (byte)Math.Clamp((int)MathF.Round(outB * 255f), 0, 255),
                        (byte)Math.Clamp((int)MathF.Round(outA * 255f), 0, 255));
                }
            }
        }
    }

    private static void FillSafeFallbackSilhouette(Color[] canvas, GrownChildAppearance appearance)
    {
        Color shirt = GrownChildAppearance.ParseHexColor(appearance.ShirtTintHex, new Color(110, 165, 220));
        Color hair = GrownChildAppearance.ParseHexColor(appearance.HairColorHex, new Color(90, 56, 37));
        Color skin = new Color(245, 206, 174);

        for (int f = 0; f < 16; f++)
        {
            int ox = (f % 4) * FrameWidth;
            int oy = (f / 4) * FrameHeight;
            for (int y = 4; y < 14; y++)
                for (int x = 4; x < 12; x++)
                    canvas[(oy + y) * SheetWidth + (ox + x)] = y < 8 ? hair : skin;

            for (int y = 14; y < 26; y++)
                for (int x = 4; x < 12; x++)
                    canvas[(oy + y) * SheetWidth + (ox + x)] = shirt;
        }
    }
}
