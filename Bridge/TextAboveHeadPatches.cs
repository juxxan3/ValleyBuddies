using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Bridge;

/// <summary>
/// Patches NPC.showTextAboveHead and NPC.drawAboveAlwaysFrontLayer to automatically wrap
/// and render compact overhead speech bubbles scaled and clamped inside the viewport.
/// </summary>
public static class TextAboveHeadPatches
{
    private static IMonitor? _monitor;

    public static bool IsApplyingRemoteSpeech { get; set; } = false;
    private static readonly Dictionary<string, (string Text, ulong Tick)> _lastRelayedByNpc = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (string Text, ulong Tick)> _lastChatOnlyEchoByNpc = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ulong> _recentChatDedupCache = new(StringComparer.Ordinal);
    private static readonly Color ChatOnlySpeechColor = new(245, 238, 215);

    public static void Reset()
    {
        _lastRelayedByNpc.Clear();
        _lastChatOnlyEchoByNpc.Clear();
        _recentChatDedupCache.Clear();
        IsApplyingRemoteSpeech = false;
        _frameBubbleRects.ResetAllScreens();
        _lastDrawTick.ResetAllScreens();
        ClearLayoutCache();
    }

    private static string NormalizeForChatDedup(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string cleaned = Utilities.FontSafeTextSanitizer.Sanitize(StripUnsupportedEmojiCharacters(input));
        if (string.IsNullOrWhiteSpace(cleaned)) return string.Empty;

        var sb = new StringBuilder(cleaned.Length);
        bool prevSpace = false;
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (c is '\r' or '\n' or '\t')
                c = ' ';
            else if (c is '\u2014' or '\u2013' or '\u2012' or '\u2015' or '\u2212')
                c = '-';

            if (char.IsWhiteSpace(c))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }

            if (c == '-')
            {
                if (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                    sb.Length--;
                sb.Append('-');
                prevSpace = true; // swallow trailing space after dash so "Wait—did" and "Wait - did" match identically
                continue;
            }

            sb.Append(char.ToLowerInvariant(c));
            prevSpace = false;
        }
        return sb.ToString().Trim();
    }

    /// <summary>
    /// v7.2.0: Single centralized, font-safe, wrap-aware NPC chat emitter with 5-second dedup cache
    /// + full multi-snippet ChatBox scan. Eliminates duplicate chat lines in ChatOnly, OverheadAndChat, and Co-op.
    /// </summary>
    public static bool TryAddDeduplicatedNpcChatMessage(string? speakerDisplayName, string? rawText, Color color)
    {
        try
        {
            if (!Context.IsWorldReady || Game1.chatBox == null || string.IsNullOrWhiteSpace(rawText))
                return false;

            string sanitized = Utilities.FontSafeTextSanitizer.Sanitize(StripUnsupportedEmojiCharacters(rawText))
                .Replace("\r\n", " ")
                .Replace("\n", " ")
                .Replace("\r", " ")
                .Trim();
            if (string.IsNullOrWhiteSpace(sanitized))
                return false;

            string speaker = string.IsNullOrWhiteSpace(speakerDisplayName) ? "Villager" : speakerDisplayName.Trim();
            string normText = NormalizeForChatDedup(sanitized);
            if (string.IsNullOrWhiteSpace(normText))
                return false;

            ulong nowTick = ModEntry.CurrentTick;
            string dedupKey = speaker.ToLowerInvariant() + "|" + normText;

            if (_recentChatDedupCache.TryGetValue(dedupKey, out ulong lastTick)
                && nowTick >= lastTick
                && nowTick - lastTick < 300UL)
            {
                return false;
            }

            // Double safety net: concatenate ALL wrapped ChatSnippets of each of the last 10 ChatMessages
            int count = Game1.chatBox.messages.Count;
            int start = Math.Max(0, count - 10);
            var concatBuf = new StringBuilder(160);
            for (int i = count - 1; i >= start; i--)
            {
                var snippets = Game1.chatBox.messages[i]?.message;
                if (snippets == null || snippets.Count == 0) continue;
                concatBuf.Clear();
                for (int j = 0; j < snippets.Count; j++)
                {
                    string? snipText = snippets[j]?.message;
                    if (!string.IsNullOrEmpty(snipText))
                    {
                        if (concatBuf.Length > 0) concatBuf.Append(' ');
                        concatBuf.Append(snipText);
                    }
                }
                string normExisting = NormalizeForChatDedup(concatBuf.ToString());
                if (!string.IsNullOrEmpty(normExisting) && normExisting.Contains(normText, StringComparison.Ordinal))
                {
                    _recentChatDedupCache[dedupKey] = nowTick;
                    return false;
                }
            }

            if (_recentChatDedupCache.Count > 128)
            {
                var expired = new List<string>();
                foreach (var kv in _recentChatDedupCache)
                {
                    if (nowTick < kv.Value || nowTick - kv.Value >= 300UL)
                        expired.Add(kv.Key);
                }
                for (int i = 0; i < expired.Count; i++)
                    _recentChatDedupCache.Remove(expired[i]);
            }

            _recentChatDedupCache[dedupKey] = nowTick;
            Game1.chatBox.addMessage($"{speaker}: {sanitized}", color);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ── Caché LRU acotado (máx. 128) de texto envuelto y dimensiones ─────────
    private const int MaxLayoutCacheEntries = 128;

    private readonly record struct BubbleLayoutKey(string RawText, bool UseElegant, int MaxWidth, string LangCode);
    private readonly record struct BubbleLayoutValue(string SafeWrappedText, float Width, float Height);

    private static readonly Dictionary<BubbleLayoutKey, LinkedListNode<(BubbleLayoutKey Key, BubbleLayoutValue Value)>> _layoutCache = new();
    private static readonly LinkedList<(BubbleLayoutKey Key, BubbleLayoutValue Value)> _layoutLru = new();
    private static string _lastCachedLang = string.Empty;
    private static bool _lastCachedElegant = true;

    public static void ClearLayoutCache()
    {
        _layoutCache.Clear();
        _layoutLru.Clear();
    }

    private static SpriteFont ResolveBubbleFont(bool useElegant)
    {
        if (useElegant && Game1.dialogueFont != null)
            return Game1.dialogueFont;
        return Game1.smallFont;
    }

    private static float ResolveBubbleFontScale(bool useElegant, string langCode)
    {
        float userScale = Math.Clamp(ModEntry.Config?.BubbleTextScale ?? 0.85f, 0.70f, 1.00f);
        if (!useElegant)
            return userScale;

        bool isCjk = langCode is "zh" or "ja" or "ko";
        float baseElegant = isCjk ? 0.74f : 0.78f;
        float ratio = userScale / 0.85f;
        return Math.Clamp(baseElegant * ratio, 0.64f, 0.94f);
    }

    private static BubbleLayoutValue GetOrComputeLayout(string rawText, bool useElegant, int maxWidth, string langCode, SpriteFont font, float scale)
    {
        if (!string.Equals(_lastCachedLang, langCode, StringComparison.Ordinal) || _lastCachedElegant != useElegant)
        {
            ClearLayoutCache();
            _lastCachedLang = langCode;
            _lastCachedElegant = useElegant;
        }

        var key = new BubbleLayoutKey(rawText, useElegant, maxWidth, langCode);
        if (_layoutCache.TryGetValue(key, out var node))
        {
            _layoutLru.Remove(node);
            _layoutLru.AddFirst(node);
            return node.Value.Value;
        }

        string safeText = SanitizeForFont(font, rawText);
        Vector2 measured = string.IsNullOrWhiteSpace(safeText)
            ? Vector2.Zero
            : font.MeasureString(safeText) * scale;

        var val = new BubbleLayoutValue(safeText, measured.X, measured.Y);
        var newNode = new LinkedListNode<(BubbleLayoutKey, BubbleLayoutValue)>((key, val));
        _layoutLru.AddFirst(newNode);
        _layoutCache[key] = newNode;

        if (_layoutCache.Count > MaxLayoutCacheEntries && _layoutLru.Last != null)
        {
            var oldest = _layoutLru.Last;
            _layoutLru.RemoveLast();
            _layoutCache.Remove(oldest.Value.Key);
        }

        return val;
    }

    // ── Capa 2: relevo limpio en conversaciones multi-turno ──────────────────
    private static readonly System.Reflection.FieldInfo? TextTimerField = AccessTools.Field(typeof(NPC), "textAboveHeadTimer");

    /// <summary>
    /// Si el hablante anterior aún muestra su burbuja con más de 600 ms restantes,
    /// la acorta a 450 ms para que se desvanezca antes de que hable el siguiente.
    /// </summary>
    public static void ShortenBubbleForHandoff(NPC? previousSpeaker)
    {
        if (previousSpeaker == null || TextTimerField == null) return;
        try
        {
            if (TextTimerField.GetValue(previousSpeaker) is int remaining && remaining > 600)
                TextTimerField.SetValue(previousSpeaker, 450);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }

    // ── Anti-colisión de burbujas por frame (PerScreen para split-screen seguro) ─
    private static readonly PerScreen<List<Rectangle>> _frameBubbleRects = new(() => new List<Rectangle>());
    private static readonly PerScreen<long> _lastDrawTick = new(() => -1);

    private static void EnsureFrameList()
    {
        long now = Game1.currentGameTime?.TotalGameTime.Ticks ?? unchecked((long)ModEntry.CurrentTick);
        if (now != _lastDrawTick.Value)
        {
            _lastDrawTick.Value = now;
            _frameBubbleRects.Value.Clear();
        }
    }

    private static Rectangle? FindCollision(Rectangle candidate)
    {
        foreach (var other in _frameBubbleRects.Value)
        {
            var inflated = other;
            inflated.Inflate(4, 4);
            if (inflated.Intersects(candidate))
                return other;
        }
        return null;
    }

    private static void ResolveBubbleOverlap(ref int boxX, ref int boxY, int boxW, int boxH, int vpW, int vpH)
    {
        EnsureFrameList();

        const int margin = 12;
        const int gap = 10;
        int maxX = vpW > 0 ? Math.Max(margin, vpW - boxW - margin) : int.MaxValue;
        int maxY = vpH > 0 ? Math.Max(margin, vpH - boxH - margin) : int.MaxValue;

        // 0) Acotar primero al viewport para evaluar colisiones en la posición final real (arregla solapamiento en esquinas)
        if (vpW > 0) boxX = Math.Clamp(boxX, margin, maxX);
        if (vpH > 0) boxY = Math.Clamp(boxY, margin, maxY);

        if (_frameBubbleRects.Value.Count == 0) return;
        if (FindCollision(new Rectangle(boxX, boxY, boxW, boxH)) == null) return;

        int origX = boxX;
        int origY = boxY;

        // 1) Apilar hacia arriba (máx. 6 intentos)
        int tryY = origY;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            var hit = FindCollision(new Rectangle(origX, tryY, boxW, boxH));
            if (hit == null)
            {
                boxX = origX;
                boxY = tryY;
                return;
            }
            tryY = hit.Value.Top - boxH - gap;
            if (tryY < margin) break;
        }

        // 2) Apilar hacia abajo (cuando el ancla está en esquina/borde superior)
        tryY = origY;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            var hit = FindCollision(new Rectangle(origX, tryY, boxW, boxH));
            if (hit == null)
            {
                boxX = origX;
                boxY = tryY;
                return;
            }
            tryY = hit.Value.Bottom + gap;
            if (tryY > maxY) break;
        }

        // 3) Desplazar al costado con más espacio libre (derecha / izquierda) con apilado vertical
        int spaceRight = vpW > 0 ? Math.Max(0, vpW - (origX + boxW) - margin) : 1000;
        int spaceLeft = Math.Max(0, origX - margin);
        int primaryDir = spaceRight >= spaceLeft ? 1 : -1;

        for (int d = 0; d < 2; d++)
        {
            int dir = d == 0 ? primaryDir : -primaryDir;
            int tryX = origX;
            for (int step = 0; step < 5; step++)
            {
                var hit = FindCollision(new Rectangle(tryX, origY, boxW, boxH));
                if (hit == null)
                {
                    boxX = tryX;
                    boxY = origY;
                    return;
                }
                tryX = dir > 0 ? hit.Value.Right + gap : hit.Value.Left - boxW - gap;
                if (tryX < margin || tryX > maxX) break;

                if (FindCollision(new Rectangle(tryX, origY, boxW, boxH)) == null)
                {
                    boxX = tryX;
                    boxY = origY;
                    return;
                }
                int upY = Math.Max(margin, origY - boxH - gap);
                if (FindCollision(new Rectangle(tryX, upY, boxW, boxH)) == null)
                {
                    boxX = tryX;
                    boxY = upY;
                    return;
                }
                int downY = Math.Min(maxY, origY + boxH + gap);
                if (FindCollision(new Rectangle(tryX, downY, boxW, boxH)) == null)
                {
                    boxX = tryX;
                    boxY = downY;
                    return;
                }
            }
        }

        // 4) Búsqueda de respaldo por cuadrícula dentro del viewport para 3-4 acompañantes en la misma esquina
        if (vpW > 0 && vpH > 0)
        {
            int stepX = Math.Max(48, boxW + gap);
            int stepY = Math.Max(40, boxH + gap);
            int bestX = origX;
            int bestY = origY;
            long bestDistSq = long.MaxValue;
            for (int cy = margin; cy <= maxY; cy += stepY)
            {
                for (int cx = margin; cx <= maxX; cx += stepX)
                {
                    if (FindCollision(new Rectangle(cx, cy, boxW, boxH)) == null)
                    {
                        long dx = cx - origX;
                        long dy = cy - origY;
                        long dSq = dx * dx + dy * dy;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestX = cx;
                            bestY = cy;
                        }
                    }
                }
            }
            boxX = bestX;
            boxY = bestY;
        }
    }

    public static void Apply(Harmony harmony, IMonitor monitor)
    {
        _monitor = monitor;
        var put = new GamePatch(harmony, typeof(TextAboveHeadPatches), monitor);
        // Auto-wrapping overhead dialogue bubbles and multiplayer speech sync
        put.On("NPC.showTextAboveHead", static () => AccessTools.FirstMethod(typeof(NPC), m => m.Name == nameof(NPC.showTextAboveHead) && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(string)),
            prefix: nameof(ShowTextAboveHead_Prefix), postfix: nameof(ShowTextAboveHead_Postfix));
        // Viewport-clamped compact speech bubbles
        put.On("NPC.drawAboveAlwaysFrontLayer", static () => AccessTools.Method(typeof(NPC), nameof(NPC.drawAboveAlwaysFrontLayer), new[] { typeof(SpriteBatch) }),
            prefix: nameof(DrawAboveAlwaysFrontLayer_Prefix));
        put.Tell();
    }

    public static bool ShowTextAboveHead_Prefix(NPC __instance, [HarmonyArgument(0)] ref string text, [HarmonyArgument(3)] ref int duration, float ___textAboveHeadAlpha, int ___textAboveHeadTimer, out (string Words, float Seen) __state)
    {
        __state = (string.Empty, 0f);
        if (ModEntry.Config?.EnableMod == false) return true;
        // v11.0.0 whoever is in the middle of a game of the season only talks about the game
        if (__instance != null && Systems.Games.GameHost.Silences(__instance))
        {
            text = string.Empty;
            return false;
        }
        if (string.IsNullOrWhiteSpace(text)) return false; // Bloquea burbujas vacías por completo

        string cleaned = Utilities.FontSafeTextSanitizer.Sanitize(StripUnsupportedEmojiCharacters(text));
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return false; // Cancela por completo la burbuja si solo contenía emojis no renderizables
        }

        // the game makes every new line begin at nothing: over another one that is still there, that is a flash
        __state = (cleaned, ___textAboveHeadTimer > Systems.Clouds.CloudSpeech.FarewellMs ? ___textAboveHeadAlpha : 0f);

        // Ancho adaptativo compacto (anti-recorte en pantallas pequeñas/Android/Steam Deck)
        int configuredWidth = Math.Clamp(ModEntry.Config?.BubbleMaxWidthPx ?? 200, 140, 360);
        int viewportCap = Game1.viewport.Width > 0 ? Math.Max(140, (int)(Game1.viewport.Width * 0.34f)) : configuredWidth;
        int effectiveMaxWidth = Math.Min(configuredWidth, viewportCap);
        bool useElegant = ModEntry.Config?.UseElegantBubbleFont != false;
        string langCode = Utilities.I18n.GetActiveLanguageCode();
        float scale = ResolveBubbleFontScale(useElegant, langCode);

        try
        {
            SpriteFont bubbleFont = ResolveBubbleFont(useElegant);
            text = Systems.Clouds.CloudSpeech.Enabled
                ? Systems.Clouds.CloudLines.Balance(cleaned, effectiveMaxWidth, scale, bubbleFont)
                : WrapToCompactBubble(cleaned, effectiveMaxWidth, scale, bubbleFont);
        }
        catch
        {
            text = cleaned;
        }

        // Duración inteligente por velocidad de lectura
        if (duration > 0 && duration <= 1600)
        {
            duration = Math.Max(duration, 1800);
        }
        else
        {
            int baseSmart = Math.Clamp(2300 + cleaned.Length * 55, 3600, 7500);
            float mult = Math.Clamp(ModEntry.Config?.BubbleDurationMultiplier ?? 1.2f, 0.8f, 2.0f);
            duration = Math.Max(duration, (int)Math.Round(baseSmart * mult));
            if (duration > 11000) duration = 11000;
        }

        return true;
    }

    public static bool DrawAboveAlwaysFrontLayer_Prefix(
        NPC __instance,
        [HarmonyArgument(0)] SpriteBatch b,
        string? ___textAboveHead,
        int ___textAboveHeadPreTimer,
        int ___textAboveHeadTimer,
        int ___textAboveHeadStyle,
        Color? ___textAboveHeadColor,
        float ___textAboveHeadAlpha)
    {
        if (ModEntry.Config?.EnableMod == false) return true;
        if (__instance == null || __instance.Sprite == null || b == null || Game1.smallFont == null || Game1.menuTexture == null)
            return true;

        // No bloquear otros elementos de drawAboveAlwaysFrontLayer si no hay globo de texto activo
        if (string.IsNullOrEmpty(___textAboveHead) || ___textAboveHeadTimer <= 0)
            return true;

        // v7.1.0 Modo solo chat: oculta por completo las burbujas flotantes para máxima visibilidad
        if (string.Equals(ModEntry.Config?.BubbleDisplayMode, "ChatOnly", StringComparison.OrdinalIgnoreCase))
            return false;

        if (___textAboveHeadPreTimer > 0)
        {
            return false;
        }

        float alpha = Math.Clamp(___textAboveHeadAlpha, 0f, 1f);
        if (alpha <= 0.01f)
        {
            return false;
        }

        try
        {
            Point standingPixel = __instance.StandingPixel;
            Vector2 vector = Game1.GlobalToLocal(new Vector2(standingPixel.X, standingPixel.Y - __instance.Sprite.SpriteHeight * 4 - 64 + __instance.yJumpOffset));
            if (___textAboveHeadStyle == 0 && !Systems.Clouds.CloudSpeech.Enabled)
            {
                vector += new Vector2(Game1.random.Next(-1, 2), Game1.random.Next(-1, 2));
            }
            if (__instance.NeedsBirdieEmoteHack())
            {
                vector.X += -__instance.GetBoundingBox().Width / 4 + 64;
            }
            if (__instance.shouldShadowBeOffset)
            {
                vector += __instance.drawOffset;
            }

            int vpW = Game1.viewport.Width;
            int vpH = Game1.viewport.Height;
            Point tilePoint = __instance.TilePoint;
            float layerDepth = Math.Clamp((float)(tilePoint.Y * 64) / 10000f + 0.001f + (float)tilePoint.X / 10000f, 0.01f, 0.99f);
            float userOpacity = Math.Clamp((ModEntry.Config?.BubbleOpacityPercent ?? 95) / 100f, 0.30f, 1.0f);
            float bgAlpha = alpha * userOpacity;
            float textAlpha = alpha * Math.Clamp(userOpacity + 0.18f, 0.60f, 1.0f);
            bool useCloudStyle = string.Equals(ModEntry.Config?.BubbleStyle, "VanillaCloud", StringComparison.OrdinalIgnoreCase);

            bool useElegant = ModEntry.Config?.UseElegantBubbleFont != false;
            string langCode = Utilities.I18n.GetActiveLanguageCode();
            SpriteFont font = ResolveBubbleFont(useElegant);
            if (font == null) return true;

            float scale = ResolveBubbleFontScale(useElegant, langCode);
            int configuredWidth = Math.Clamp(ModEntry.Config?.BubbleMaxWidthPx ?? 200, 140, 360);
            int viewportCap = vpW > 0 ? Math.Max(140, (int)(vpW * 0.34f)) : configuredWidth;
            int effectiveMaxWidth = Math.Min(configuredWidth, viewportCap);

            var layout = GetOrComputeLayout(___textAboveHead, useElegant, effectiveMaxWidth, langCode, font, scale);
            string safeText = layout.SafeWrappedText;
            if (string.IsNullOrWhiteSpace(safeText))
            {
                return false;
            }

            // v11.0.0 living clouds: everything about them is in Systems/Clouds
            if (Systems.Clouds.CloudSpeech.Enabled)
            {
                Systems.Clouds.CloudSpeech.Show(b, __instance, safeText, font, scale, new Vector2(layout.Width, layout.Height),
                    vector + new Vector2(0f, 90f), ___textAboveHeadTimer, userOpacity, vpW, vpH);
                return false;
            }

            int padX = Math.Max(16, (int)Math.Round((useElegant ? 20f : 18f) * scale));
            int padY = Math.Max(12, (int)Math.Round((useElegant ? 15f : 13f) * scale));
            int boxW = Math.Max(64, (int)Math.Ceiling(layout.Width) + padX * 2);
            int boxH = Math.Max(48, (int)Math.Ceiling(layout.Height) + padY * 2);

            if (useCloudStyle)
            {
                // Alinear al grid de 4px de Stardew Valley para esquinas redondeadas nítidas
                boxW = ((boxW + 3) / 4) * 4;
                boxH = ((boxH + 3) / 4) * 4;
            }

            int boxX = (int)Math.Round(vector.X - boxW / 2f);
            int boxY = (int)Math.Round(vector.Y) - Math.Max(0, boxH - 56);

            // Capa 1 anti-colisión (acota primero al viewport y resuelve solapamientos incluso en esquinas)
            int reserveH = useCloudStyle ? boxH + 8 : boxH;
            ResolveBubbleOverlap(ref boxX, ref boxY, boxW, reserveH, vpW, vpH);
            _frameBubbleRects.Value.Add(new Rectangle(boxX, boxY, boxW, reserveH));

            if (useCloudStyle)
            {
                int pointerX = Math.Clamp((int)Math.Round(vector.X), boxX + 20, Math.Max(boxX + 20, boxX + boxW - 28));
                DrawVanillaCloudBubble(b, boxX, boxY, boxW, boxH, pointerX, bgAlpha, layerDepth);
            }
            else
            {
                IClickableMenu.drawTextureBox(
                    b,
                    Game1.menuTexture,
                    new Rectangle(0, 256, 60, 60),
                    boxX,
                    boxY,
                    boxW,
                    boxH,
                    Color.White * bgAlpha,
                    scale: 0.75f,
                    drawShadow: userOpacity >= 0.70f,
                    draw_layer: layerDepth);
            }

            Color baseTextColor = useCloudStyle
                ? new Color(74, 46, 27)
                : (___textAboveHeadColor ?? Game1.textColor);
            Vector2 textPos = new Vector2(boxX + padX, boxY + padY);
            float textLayer = Math.Min(1f, layerDepth + 0.0002f);

            b.DrawString(
                font,
                safeText,
                textPos + new Vector2(1f, 1f),
                (useCloudStyle ? new Color(214, 198, 174) : Game1.textShadowColor) * (textAlpha * 0.40f),
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                textLayer);

            b.DrawString(
                font,
                safeText,
                textPos,
                baseTextColor * textAlpha,
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                Math.Min(1f, textLayer + 0.0001f));

            // v7.1.0: Emotes are already drawn once by Character.draw in Stardew Valley 1.6;
            // do not draw a second duplicate emote above the text bubble.

            return false;
        }
        catch (Exception ex)
        {
            _monitor?.Log($"Error in DrawAboveAlwaysFrontLayer_Prefix: {ex.Message}", LogLevel.Trace);
            return true;
        }
    }

    /// <summary>
    /// Elimina caracteres emoji, pares sustitutos y símbolos no soportados por el rasterizador SpriteText de Stardew Valley,
    /// preservando 100% caracteres CJK, cirílicos, acentos latinos y signos de puntuación legítimos.
    /// </summary>
    public static string StripUnsupportedEmojiCharacters(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        var sb = new System.Text.StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];

            // Pares sustitutos (todos los emojis modernos en UTF-16 como 🌾, 🐮, 🥱, 👋, etc.)
            if (char.IsSurrogate(c))
            {
                if (char.IsHighSurrogate(c) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
                {
                    i++;
                }
                continue;
            }

            // Selectores de variación, unión de ancho cero y espacios invisibles
            if (c is >= '\uFE00' and <= '\uFE0F' or '\u200D' or '\u200B' or '\uFEFF')
            {
                continue;
            }

            // Símbolos misceláneos y dingbats (⛏, ✂, ☕, ⏰, etc.)
            if (c is >= '\u2300' and <= '\u23FF' or >= '\u2600' and <= '\u27BF' or >= '\u2B00' and <= '\u2BFF')
            {
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    public static void ShowTextAboveHead_Postfix(NPC __instance, [HarmonyArgument(0)] string text, [HarmonyArgument(3)] int duration, ref float ___textAboveHeadAlpha, int ___textAboveHeadPreTimer, int ___textAboveHeadTimer, (string Words, float Seen) __state)
    {
        try
        {
            string rawText = !string.IsNullOrWhiteSpace(__state.Words) ? __state.Words : StripUnsupportedEmojiCharacters(text);
            if (__state.Seen > ___textAboveHeadAlpha && ___textAboveHeadPreTimer <= 0 && ___textAboveHeadTimer > 0)
                ___textAboveHeadAlpha = __state.Seen;
            if (__instance != null)
                Systems.Clouds.CloudSpeech.Begin(__instance, rawText);

            // v7.1.0 Modo solo chat: redirige burbujas locales cercanas al chat inferior izquierdo sin duplicar
            if (__instance != null
                && !string.IsNullOrWhiteSpace(rawText)
                && string.Equals(ModEntry.Config?.BubbleDisplayMode, "ChatOnly", StringComparison.OrdinalIgnoreCase)
                && Game1.player != null
                && __instance.currentLocation == Game1.currentLocation)
            {
                float dist = Vector2.Distance(__instance.Tile, Game1.player.Tile);
                if (dist <= 18f)
                {
                    ulong nowTick = ModEntry.CurrentTick;
                    string singleLine = rawText.Replace("\r\n", " ").Replace("\n", " ").Trim();
                    bool duplicateRecent = _lastChatOnlyEchoByNpc.TryGetValue(__instance.Name, out var prevEcho)
                        && string.Equals(prevEcho.Text, singleLine, StringComparison.Ordinal)
                        && nowTick >= prevEcho.Tick
                        && nowTick - prevEcho.Tick < 90UL;

                    if (!duplicateRecent && !string.IsNullOrWhiteSpace(singleLine))
                    {
                        _lastChatOnlyEchoByNpc[__instance.Name] = (singleLine, nowTick);
                        string speakerDisplay = __instance.displayName ?? __instance.Name;
                        // Small delay (25ms local, 120ms remote) lets themed ambient/banter chat echoes win first,
                        // while TryAddDeduplicatedNpcChatMessage cleanly absorbs any duplicate.
                        int delayMs = IsApplyingRemoteSpeech ? 120 : 25;
                        DelayedAction.functionAfterDelay(() =>
                        {
                            TryAddDeduplicatedNpcChatMessage(speakerDisplay, singleLine, ChatOnlySpeechColor);
                        }, delayMs);
                    }
                }
            }

            if (Game1.IsMultiplayer && !IsApplyingRemoteSpeech && __instance != null && !string.IsNullOrWhiteSpace(rawText) && __instance.currentLocation != null)
            {
                ulong currentTick = ModEntry.CurrentTick;
                if (_lastRelayedByNpc.TryGetValue(__instance.Name, out var last) &&
                    string.Equals(last.Text, rawText, StringComparison.Ordinal) &&
                    currentTick >= last.Tick &&
                    currentTick - last.Tick < 30UL)
                {
                    return;
                }

                _lastRelayedByNpc[__instance.Name] = (rawText, currentTick);
                ModEntry.MultiplayerSync?.RelayNpcSpeechToPeers(__instance, rawText, duration > 0 ? duration : 3500);
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"Error in ShowTextAboveHead_Postfix: {ex}", LogLevel.Trace);
        }
    }

    /// <summary>
    /// Draws a pixel-art 4px-grid Stardew Valley vanilla cream-and-brown rounded passing-thought cloud bubble
    /// with seamless non-overlapping alpha layers (zero dark seams at any opacity 30%-100%) and authentic bottom pointer tail.
    /// </summary>
    private static void DrawVanillaCloudBubble(SpriteBatch b, int x, int y, int w, int h, int pointerX, float alpha, float layerDepth)
    {
        Texture2D? px = Game1.staminaRect;
        if (px == null || w < 32 || h < 28) return;

        // Paleta exacta del globo de pensamiento vanilla de Stardew Valley
        Color shadow    = new Color(56, 38, 26) * (alpha * 0.18f);
        Color border    = new Color(104, 68, 44) * alpha;
        Color highlight = new Color(255, 253, 248) * alpha;
        Color fill      = new Color(252, 246, 232) * alpha;
        Color innerShade = new Color(230, 217, 194) * alpha;

        float dShadow = Math.Max(0.001f, layerDepth - 0.0002f);
        float dMain   = layerDepth;

        // Sombra suave inferior/derecha
        if (alpha >= 0.55f)
        {
            b.Draw(px, new Rectangle(x + 12, y + h, Math.Max(4, w - 24), 4), null, shadow, 0f, Vector2.Zero, SpriteEffects.None, dShadow);
            b.Draw(px, new Rectangle(x + w, y + 12, 4, Math.Max(4, h - 24)), null, shadow, 0f, Vector2.Zero, SpriteEffects.None, dShadow);
        }

        // Posición alineada a 4px de la colita inferior
        int tailX = x + (((Math.Clamp(pointerX - 6, x + 16, Math.Max(x + 16, x + w - 28)) - x) / 4) * 4);
        int leftBottomW = Math.Max(0, tailX - (x + 12));
        int rightBottomStart = tailX + 12;
        int rightBottomW = Math.Max(0, (x + w - 12) - rightBottomStart);

        // Borde redondeado 4px-grid (radio 12px = 3 píxeles SDV) sin solapar con el relleno
        b.Draw(px, new Rectangle(x + 12, y, w - 24, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x, y + 12, 4, h - 24), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + w - 4, y + 12, 4, h - 24), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        if (leftBottomW > 0)
            b.Draw(px, new Rectangle(x + 12, y + h - 4, leftBottomW, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        if (rightBottomW > 0)
            b.Draw(px, new Rectangle(rightBottomStart, y + h - 4, rightBottomW, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);

        // Esquinas redondeadas (escalones 4px)
        b.Draw(px, new Rectangle(x + 8, y + 4, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 4, y + 8, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + w - 12, y + 4, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + w - 8, y + 8, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 8, y + h - 8, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 4, y + h - 12, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + w - 12, y + h - 8, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + w - 8, y + h - 12, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);

        // Relleno crema cálido en bandas disjuntas (0 costuras de alfa al usar opacidad < 100%)
        b.Draw(px, new Rectangle(x + 12, y + 4, w - 24, 4), null, highlight, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 8, y + 8, w - 16, 4), null, fill, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 4, y + 12, w - 8, h - 24), null, fill, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 8, y + h - 12, w - 16, 4), null, fill, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(x + 12, y + h - 8, w - 24, 4), null, innerShade, 0f, Vector2.Zero, SpriteEffects.None, dMain);

        // Colita de diálogo vanilla integrada al borde inferior
        b.Draw(px, new Rectangle(tailX, y + h - 4, 12, 4), null, innerShade, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(tailX, y + h, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(tailX + 4, y + h, 4, 4), null, innerShade, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(tailX + 8, y + h, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
        b.Draw(px, new Rectangle(tailX + 4, y + h + 4, 4, 4), null, border, 0f, Vector2.Zero, SpriteEffects.None, dMain);
    }

    private static float MeasureTextWidth(string text, float scale, SpriteFont? font = null)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        SpriteFont? f = font ?? Game1.smallFont;
        if (f != null)
        {
            try
            {
                return f.MeasureString(text).X * scale;
            }
            catch
            {
                return f.MeasureString(SanitizeForFont(f, text)).X * scale;
            }
        }
        return SpriteText.getWidthOfString(text, 999999) * scale;
    }

    private static string SanitizeForFont(SpriteFont font, string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        try
        {
            _ = font.MeasureString(text);
            return text;
        }
        catch
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c is '\n' or '\r' or ' ')
                {
                    sb.Append(c);
                    continue;
                }
                try
                {
                    _ = font.MeasureString(c.ToString());
                    sb.Append(c);
                }
                catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            }
            return sb.ToString();
        }
    }

    private const string NeverOpensALine = "\uFF0C\u3002\uFF01\uFF1F\u3001\uFF1B\uFF1A\uFF09\u300D\u300F\u201D\u2019\u2026\uFF5E\u30FC.,!?;:)~";
    private const string NeverClosesALine = "\uFF08\u300C\u300E\u201C\u2018(";

    /// <summary>
    /// v13.0.0 Where a row of Chinese or Japanese letters is cut when the last one no longer fits: never just before a comma or
    /// another closing mark, never just after an opening one, and never in the middle of a name written in our alphabet.
    /// </summary>
    private static int WhereToBreak(StringBuilder row)
    {
        int last = row.Length - 1;
        for (int cut = last; cut > row.Length / 2; cut--)
        {
            char before = row[cut - 1], after = row[cut];
            bool isSplitWord = before < 128 && after < 128 && char.IsLetterOrDigit(before) && char.IsLetterOrDigit(after);
            if (!isSplitWord && NeverOpensALine.IndexOf(after) < 0 && NeverClosesALine.IndexOf(before) < 0)
                return cut;
        }
        return last;
    }

    public static string WrapToCompactBubble(string text, int maxPixelWidth)
    {
        bool useElegant = ModEntry.Config?.UseElegantBubbleFont != false;
        string langCode = Utilities.I18n.GetActiveLanguageCode();
        float scale = ResolveBubbleFontScale(useElegant, langCode);
        return WrapToCompactBubble(text, maxPixelWidth, scale, ResolveBubbleFont(useElegant));
    }

    /// <summary>
    /// Wraps text based on active bubble font * scale character metrics so that each line does not exceed maxPixelWidth.
    /// Preserves existing explicit line breaks and supports CJK character-by-character fallback.
    /// </summary>
    public static string WrapToCompactBubble(string text, int maxPixelWidth, float scale, SpriteFont? font = null)
    {
        if (string.IsNullOrEmpty(text)) return text;

        if (!text.Contains(' ') && !text.Contains('\n') && !text.Contains('\r') && MeasureTextWidth(text, scale, font) <= maxPixelWidth)
            return text;

        var resultLines = new List<string>();
        string[] rawLines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        foreach (string rawLine in rawLines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                resultLines.Add(string.Empty);
                continue;
            }

            // Quick check: does the line already fit within maxPixelWidth?
            if (MeasureTextWidth(rawLine, scale, font) <= maxPixelWidth)
            {
                resultLines.Add(rawLine);
                continue;
            }

            // Line exceeds compact width -> wrap word by word with CJK character fallback
            string[] words = rawLine.Split(' ');
            string currentLine = string.Empty;

            foreach (string word in words)
            {
                if (string.IsNullOrEmpty(word)) continue;

                if (MeasureTextWidth(word, scale, font) <= maxPixelWidth)
                {
                    string candidate = string.IsNullOrEmpty(currentLine) ? word : currentLine + " " + word;
                    if (MeasureTextWidth(candidate, scale, font) > maxPixelWidth && !string.IsNullOrEmpty(currentLine))
                    {
                        resultLines.Add(currentLine);
                        currentLine = word;
                    }
                    else
                    {
                        currentLine = candidate;
                    }
                }
                else
                {
                    // Word itself exceeds maxPixelWidth (e.g. CJK sentence or unbreakable word)
                    if (!string.IsNullOrEmpty(currentLine))
                    {
                        resultLines.Add(currentLine);
                        currentLine = string.Empty;
                    }

                    var charBuffer = new StringBuilder();
                    for (int i = 0; i < word.Length; i++)
                    {
                        charBuffer.Append(word[i]);
                        if (MeasureTextWidth(charBuffer.ToString(), scale, font) > maxPixelWidth)
                        {
                            if (charBuffer.Length > 1)
                            {
                                int cut = WhereToBreak(charBuffer);
                                resultLines.Add(charBuffer.ToString(0, cut));
                                charBuffer.Remove(0, cut);
                            }
                            else
                            {
                                resultLines.Add(charBuffer.ToString());
                                charBuffer.Clear();
                            }
                        }
                    }
                    currentLine = charBuffer.ToString();
                }
            }

            if (!string.IsNullOrEmpty(currentLine))
            {
                resultLines.Add(currentLine);
            }
        }

        return string.Join("\n", resultLines);
    }
}
