namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

public enum CompanionHudActivityIcon
{
    Following,
    Waiting,
    Watering,
    Mining,
    Fishing,
    Animals,
    Harvesting,
    Chores,
    Tidying
}

public readonly record struct CompanionHudSnapshot(
    NPC PrimaryNpc,
    int ExtraCount,
    string StatusI18nKey,
    CompanionHudActivityIcon Icon,
    bool IsFollowing
);

/// <summary>
/// Renders a discreet parchment Mini-HUD (top-left, auto-offset in Mines/Volcano) with real NPC portrait,
/// name, extra count, and native status icon, plus an off-screen viewport-edge Radar Arrow when the
/// companion is in the same map but outside the visible camera. Zero Harmony patches; uses SMAPI RenderedHud.
/// </summary>
public sealed class CompanionMiniHudService
{
    public static CompanionMiniHudService Instance { get; } = new();

    private const int MaxVisibleRows = 4;
    private const int MaxRadarArrows = 4;

    private readonly List<(Rectangle RowRect, NPC Npc)> _rowHitboxes = new(MaxVisibleRows);
    private readonly (string NameLabel, string StatusText, int BackpackCount, bool ShowMorale, float MoraleRatio, bool IsRecovering)[] _rowBuffer = new (string, string, int, bool, float, bool)[MaxVisibleRows];
    private Rectangle _lastHudBounds = Rectangle.Empty;
    private bool _hudDrawnThisFrame;

    // N-09: lista de snapshots reutilizada y cache de textos resueltos por (clave, idioma activo).
    private readonly List<CompanionHudSnapshot> _snapshotBuffer = new(4);
    private readonly Dictionary<string, string> _resolvedTextCache = new(StringComparer.Ordinal);
    private string _resolvedTextCacheLang = string.Empty;

    internal string ResolveCachedText(string key)
    {
        string lang = I18n.GetActiveLanguageCode();
        if (!string.Equals(lang, _resolvedTextCacheLang, StringComparison.Ordinal))
        {
            _resolvedTextCache.Clear();
            _resolvedTextCacheLang = lang;
        }

        if (!_resolvedTextCache.TryGetValue(key, out string? text))
        {
            text = I18n.Get(key);
            // No cachear claves sin resolver (I18n devuelve la propia clave si aun no hay traducciones).
            if (!string.Equals(text, key, StringComparison.Ordinal))
                _resolvedTextCache[key] = text;
        }
        return text;
    }

    private CompanionMiniHudService() { }

    public void Reset()
    {
        _lastHudBounds = Rectangle.Empty;
        _hudDrawnThisFrame = false;
        _rowHitboxes.Clear();
        _snapshotBuffer.Clear();
        _resolvedTextCache.Clear();
        _resolvedTextCacheLang = string.Empty;
    }

    private NPC? ResolveClickedNpc(int uiX, int uiY)
    {
        // the card keeps its places in its own pixels, which on a phone are not those of the interface
        float size = PhoneScreen.CornerSize;
        (uiX, uiY) = (PhoneScreen.In(uiX, size), PhoneScreen.In(uiY, size));
        if (!_hudDrawnThisFrame || _lastHudBounds.IsEmpty || !_lastHudBounds.Contains(uiX, uiY))
            return null;

        if (!Context.IsWorldReady || Game1.player == null || Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.eventUp)
            return null;

        for (int i = 0; i < _rowHitboxes.Count; i++)
        {
            if (_rowHitboxes[i].RowRect.Contains(uiX, uiY))
                return _rowHitboxes[i].Npc;
        }

        var snap = NpcActionExecutor.Instance.GetCompanionHudSnapshot(Game1.player.UniqueMultiplayerID);
        return snap?.PrimaryNpc;
    }

    public bool TryHandleLeftClick(int uiX, int uiY)
    {
        if (Card.LivingCard.Enabled && Card.LivingCard.Touch(uiX, uiY))
            return true;

        NPC? clickedNpc = ResolveClickedNpc(uiX, uiY);
        if (clickedNpc == null || Game1.player == null)
            return false;

        if (Clouds.CloudWheel.Enabled)
        {
            NpcActionExecutor.Instance.ShowFollowerActionMenu(clickedNpc, Game1.player);
            return true;
        }
        Game1.playSound("smallSelect");
        Game1.activeClickableMenu = new CompanionQuickBarMenu(clickedNpc, Game1.player);
        return true;
    }

    public bool TryHandleRightClick(int uiX, int uiY)
    {
        if (Card.LivingCard.Enabled && Card.LivingCard.Touch(uiX, uiY))
            return true;

        NPC? clickedNpc = ResolveClickedNpc(uiX, uiY);
        if (clickedNpc == null || Game1.player == null)
            return false;

        Game1.playSound("smallSelect");
        NpcActionExecutor.Instance.ShowFollowerActionMenu(clickedNpc, Game1.player);
        return true;
    }

    public void Draw(SpriteBatch b)
    {
        _hudDrawnThisFrame = false;
        _lastHudBounds = Rectangle.Empty;
        _rowHitboxes.Clear();
        HudCorner.Report(HudCorner.CompanionCard, Rectangle.Empty);

        if (!Context.IsWorldReady || Game1.player == null || b == null)
            return;
        if (ModEntry.Config?.EnableMod == false)
            return;
        if (!Game1.displayHUD || Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null || Game1.game1.takingMapScreenshot)
            return;

        bool showHud = ModEntry.Config?.ShowCompanionMiniHud != false;
        bool showRadar = ModEntry.Config?.ShowCompanionRadarArrow != false;
        if (!showHud && !showRadar)
            return;

        var snapshots = _snapshotBuffer;
        NpcActionExecutor.Instance.GetCompanionHudSnapshotsInto(Game1.player.UniqueMultiplayerID, snapshots);
        bool living = showHud && Card.LivingCard.Enabled;
        if (living)
        {
            // v11.0.0 The companions themselves, leaning out of their clouds; the parchment card stays for those who prefer it
            showHud = false;
            bool bottom = (ModEntry.Config?.MiniHudPosition ?? string.Empty).Trim().Equals("BottomLeft", StringComparison.OrdinalIgnoreCase);
            Rectangle taken = Card.LivingCard.Draw(b, snapshots, Game1.currentLocation is MineShaft or VolcanoDungeon, bottom);
            if (!bottom)
                HudCorner.Report(HudCorner.CompanionCard, taken);
        }
        if (snapshots.Count == 0)
            return;

        if (showHud)
        {
            DrawMiniHudCard(b, snapshots);
        }

        // whoever goes along in a plane or in a kart is right there: nobody has to be told where to look
        if (showRadar && !Air.Flight.FlightHost.HidesMap)
        {
            int drawnRadars = 0;
            for (int i = 0; i < snapshots.Count && drawnRadars < MaxRadarArrows; i++)
            {
                var npc = snapshots[i].PrimaryNpc;
                if (npc != null && npc.currentLocation != null && npc.currentLocation == Game1.currentLocation)
                {
                    if (living)
                        Card.LivingCard.PointAt(b, npc);
                    else if (DrawOffscreenRadarArrow(b, npc))
                        drawnRadars++;
                }
            }
        }
    }

    private void DrawMiniHudCard(SpriteBatch b, List<CompanionHudSnapshot> snapshots)
    {
        var loc = Game1.currentLocation;
        bool isMineOrVolcano = loc is MineShaft || loc is VolcanoDungeon;

        int visibleCount = Math.Min(snapshots.Count, MaxVisibleRows);
        int overflow = Math.Max(0, snapshots.Count - MaxVisibleRows);

        float size = PhoneScreen.CornerSize;                        // always 1 on a computer
        (int X, int Y) view = PhoneScreen.View(size);
        SpriteFont font = Game1.smallFont;
        float nameScale = 0.85f;
        float statusScale = 0.72f;
        int portraitSize = 44;
        int rowHeight = 60;
        int padTop = 10;
        int padBottom = 10;

        int maxTextColWidth = 0;
        bool anyBackpackBadge = false;

        for (int i = 0; i < visibleCount; i++)
        {
            var snap = snapshots[i];
            var npc = snap.PrimaryNpc;
            string baseName = npc.displayName ?? npc.Name;
            string nameLabel = (i == visibleCount - 1 && overflow > 0)
                ? $"{baseName} (+{overflow})"
                : baseName;
            string statusText = ResolveCachedText(snap.StatusI18nKey);

            int bpCount = ModEntry.Config?.EnableCompanionBackpack != false
                ? CompanionBackpackService.Instance.GetStoredItemCount(npc.Name)
                : 0;
            if (bpCount > 0)
                anyBackpackBadge = true;

            bool showMorale = false;
            float moraleRatio = 1f;
            bool recovering = false;
            if (NpcActionExecutor.IsUndergroundDangerLocation(npc.currentLocation)
                && NpcActionExecutor.Instance.TryGetCompanionState(npc.Name, out var st)
                && st.MaxMorale > 0)
            {
                showMorale = true;
                recovering = st.IsRecoveringBreath;
                moraleRatio = recovering ? 0f : Math.Clamp((float)st.CurrentMorale / st.MaxMorale, 0f, 1f);
            }

            Vector2 nameSize = font.MeasureString(CompanionUiTheme.SafeMeasureText(font, nameLabel)) * nameScale;
            Vector2 statusSize = font.MeasureString(CompanionUiTheme.SafeMeasureText(font, statusText)) * statusScale;
            int colW = Math.Max((int)Math.Ceiling(nameSize.X), (int)Math.Ceiling(statusSize.X) + 22);
            if (colW > maxTextColWidth)
                maxTextColWidth = colW;

            _rowBuffer[i] = (nameLabel, statusText, bpCount, showMorale, moraleRatio, recovering);
        }

        int badgeReserve = anyBackpackBadge ? 62 : 0;
        int maxAllowedW = Math.Max(190, Math.Min(360, view.X - 32));
        int cardW = CompanionUiTheme.ClampSize(16 + portraitSize + 10 + maxTextColWidth + badgeReserve + 16, 184, maxAllowedW);
        int cardH = padTop + visibleCount * rowHeight + padBottom;

        string posPref = (ModEntry.Config?.MiniHudPosition ?? "TopLeft").Trim();
        int x = 16;
        bool bottomLeft = posPref.Equals("BottomLeft", StringComparison.OrdinalIgnoreCase);
        // v10.0.1 Inside houses the game moves the toolbar to the top: a wide card opens below it instead of covering the first tools.
        int y;
        if (PhoneScreen.IsPhone)
            (x, y) = PhoneScreen.Corner(cardW, cardH, 16, isMineOrVolcano ? 92 : 16, bottomLeft, size);
        else y = bottomLeft
            ? Math.Max(16, view.Y - cardH - 16)
            : HudCorner.FirstFreeRow(HudCorner.CompanionCard, HudCorner.BelowToolbar(HudCorner.BelowGameSigns(isMineOrVolcano ? 92 : 16), x, cardW), x, cardW);
        if (!bottomLeft)
            HudCorner.Report(HudCorner.CompanionCard, PhoneScreen.Out(new Rectangle(x, y, cardW, cardH), size));
        PhoneScreen.Open(b, size);

        // Unified parchment frame
        IClickableMenu.drawTextureBox(
            b,
            Game1.menuTexture,
            new Rectangle(0, 256, 60, 60),
            x, y, cardW, cardH,
            Color.White * 0.95f,
            scale: 0.75f,
            drawShadow: true);

        // a phone keeps the last touch as if it was a mouse, so there no row is ever under it
        int mx = PhoneScreen.IsPhone ? -1 : Game1.getMouseX(ui_scale: true);
        int my = PhoneScreen.IsPhone ? -1 : Game1.getMouseY(ui_scale: true);
        bool hoveredAnyRow = false;
        Color dividerColor = CompanionUiTheme.WoodBorder * 0.35f;

        for (int i = 0; i < visibleCount; i++)
        {
            var snap = snapshots[i];
            var npc = snap.PrimaryNpc;
            var row = _rowBuffer[i];

            int rowY = y + padTop + i * rowHeight;
            var rowRect = new Rectangle(x + 6, rowY, cardW - 12, rowHeight);
            bool rowHovered = rowRect.Contains(mx, my);
            if (rowHovered)
            {
                hoveredAnyRow = true;
                b.Draw(Game1.staminaRect, rowRect, CompanionUiTheme.CardHover * 0.72f);
                b.Draw(Game1.staminaRect, new Rectangle(rowRect.X, rowRect.Y + 3, 3, rowRect.Height - 6), CompanionUiTheme.GoldAccent);
            }

            // Subtle horizontal divider between rows
            if (i > 0)
            {
                b.Draw(Game1.staminaRect, new Rectangle(x + 12, rowY - 1, cardW - 24, 1), dividerColor);
            }

            // Portrait frame + real NPC portrait
            int px = x + 12;
            int py = rowY + (rowHeight - portraitSize) / 2;
            b.Draw(Game1.staminaRect, new Rectangle(px - 2, py - 2, portraitSize + 4, portraitSize + 4), rowHovered ? CompanionUiTheme.GoldAccent : (CompanionUiTheme.WoodBorder * 0.85f));
            b.Draw(Game1.staminaRect, new Rectangle(px, py, portraitSize, portraitSize), CompanionUiTheme.CardFill);

            if (npc.Portrait != null)
            {
                b.Draw(
                    npc.Portrait,
                    new Rectangle(px, py, portraitSize, portraitSize),
                    new Rectangle(0, 0, 64, 64),
                    Color.White);
            }
            else
            {
                b.Draw(
                    Game1.mouseCursors,
                    new Rectangle(px + 8, py + 8, 28, 28),
                    new Rectangle(211, 428, 7, 6),
                    Color.White);
            }

            // Right-side Backpack pill badge (X/6) if companion is carrying items
            int rightLimit = x + cardW - 14;
            if (row.BackpackCount > 0)
            {
                int pillW = 54;
                int pillH = 22;
                var pillRect = new Rectangle(rightLimit - pillW, rowY + 6, pillW, pillH);
                CompanionUiTheme.DrawPillBadge(b, pillRect, string.Empty, CompanionUiTheme.BadgeFill, Color.White);

                var chestData = ItemRegistry.GetDataOrErrorItem("(BC)130");
                if (chestData != null)
                {
                    Rectangle cSrc = chestData.GetSourceRect();
                    b.Draw(chestData.GetTexture(), new Rectangle(pillRect.X + 4, pillRect.Y + 2, 11, 18), cSrc, Color.White);
                }
                string countStr = $"{row.BackpackCount}/{CompanionBackpackService.MaxSlots}";
                b.DrawString(font, countStr, new Vector2(pillRect.X + 18, pillRect.Y + 2), Color.White, 0f, Vector2.Zero, 0.62f, SpriteEffects.None, 0.96f);
                rightLimit = pillRect.X - 6;
            }

            // Name line (safe ellipsis truncation)
            int tx = px + portraitSize + 10;
            int ty = rowY + 4;
            float maxNameW = Math.Max(40f, rightLimit - tx);
            CompanionUiTheme.DrawEllipsisText(b, font, row.NameLabel, new Vector2(tx, ty), maxNameW, Game1.textColor, nameScale, drawShadow: true);

            // Status native sprite + brief localized status
            int sy = rowY + 28;
            DrawStatusIcon(b, snap.Icon, tx, sy);
            float maxStatusW = Math.Max(40f, (x + cardW - 14) - (tx + 20));
            CompanionUiTheme.DrawEllipsisText(b, font, row.StatusText, new Vector2(tx + 20, sy + 1), maxStatusW, Game1.textColor * 0.88f, statusScale);

            // Cave morale progress bar (4px) directly below status when inside Mines/Skull Cavern/Volcano
            if (row.ShowMorale)
            {
                int barW = Math.Max(48, (x + cardW - 16) - tx);
                var barRect = new Rectangle(tx, rowY + rowHeight - 9, barW, 4);
                Color barFill = row.IsRecovering || row.MoraleRatio < 0.25f
                    ? CompanionUiTheme.MoraleRed
                    : (row.MoraleRatio <= 0.50f ? CompanionUiTheme.MoraleAmber : CompanionUiTheme.MoraleGreen);
                CompanionUiTheme.DrawProgressBar(b, barRect, row.MoraleRatio, barFill, CompanionUiTheme.BarBack);
            }

            _rowHitboxes.Add((new Rectangle(x, rowY, cardW, rowHeight), npc));
        }

        PhoneScreen.Close(b, size);
        _lastHudBounds = new Rectangle(x, y, cardW, cardH);
        _hudDrawnThisFrame = true;

        if (hoveredAnyRow)
        {
            string hint = CompanionUiTheme.SafeMeasureText(font, ResolveCachedText("hud.minihud.hover_hint"));
            if (!string.IsNullOrEmpty(hint))
            {
                IClickableMenu.drawHoverText(b, hint, font);
            }
        }
    }

    private static void DrawStatusIcon(SpriteBatch b, CompanionHudActivityIcon icon, int x, int y)
    {
        switch (icon)
        {
            case CompanionHudActivityIcon.Following:
                // Small red heart from mouseCursors
                b.Draw(Game1.mouseCursors, new Rectangle(x, y + 2, 15, 13), new Rectangle(211, 428, 7, 6), Color.White);
                break;
            case CompanionHudActivityIcon.Waiting:
                // Small clock/wait icon from mouseCursors
                b.Draw(Game1.mouseCursors, new Rectangle(x, y + 1, 15, 15), new Rectangle(434, 475, 9, 9), Color.White);
                break;
            case CompanionHudActivityIcon.Watering:
                var canData = ItemRegistry.GetDataOrErrorItem("(T)WateringCan");
                if (canData != null)
                    b.Draw(canData.GetTexture(), new Rectangle(x, y, 16, 16), canData.GetSourceRect(), Color.White);
                break;
            case CompanionHudActivityIcon.Mining:
                var pickData = ItemRegistry.GetDataOrErrorItem("(T)Pickaxe");
                if (pickData != null)
                    b.Draw(pickData.GetTexture(), new Rectangle(x, y, 16, 16), pickData.GetSourceRect(), Color.White);
                break;
            case CompanionHudActivityIcon.Fishing:
                var rodData = ItemRegistry.GetDataOrErrorItem("(T)BambooPole");
                if (rodData != null)
                    b.Draw(rodData.GetTexture(), new Rectangle(x, y, 16, 16), rodData.GetSourceRect(), Color.White);
                break;
            case CompanionHudActivityIcon.Animals:
                // Heart/animal care
                b.Draw(Game1.mouseCursors, new Rectangle(x, y + 2, 15, 13), new Rectangle(211, 428, 7, 6), Color.HotPink);
                break;
            case CompanionHudActivityIcon.Harvesting:
                // Scythe / crop star icon from mouseCursors
                b.Draw(Game1.mouseCursors, new Rectangle(x, y + 1, 15, 15), new Rectangle(346, 392, 8, 8), Color.White);
                break;
            case CompanionHudActivityIcon.Tidying:
                var chestData = ItemRegistry.GetDataOrErrorItem("(BC)130");
                if (chestData != null)
                    b.Draw(chestData.GetTexture(), new Rectangle(x + 4, y, 8, 16), chestData.GetSourceRect(), Color.White);
                break;
            default:
                // Star/chores icon from mouseCursors
                b.Draw(Game1.mouseCursors, new Rectangle(x, y + 1, 15, 15), new Rectangle(294, 392, 16, 16), Color.White);
                break;
        }
    }

    private static bool DrawOffscreenRadarArrow(SpriteBatch b, NPC npc)
    {
        Vector2 npcWorld = npc.getStandingPosition();
        Vector2 screenPos = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, npcWorld));

        int vpW = Game1.uiViewport.Width;
        int vpH = Game1.uiViewport.Height;
        if (vpW <= 80 || vpH <= 80)
            return false;

        // Already visible inside viewport (with small 16px tolerance)
        if (screenPos.X >= 16 && screenPos.X <= vpW - 16 && screenPos.Y >= 16 && screenPos.Y <= vpH - 16)
            return false;

        Vector2 center = new Vector2(vpW / 2f, vpH / 2f);
        Vector2 dir = screenPos - center;
        if (dir.LengthSquared() < 1f)
            return false;
        dir.Normalize();

        float margin = 38f;
        float halfW = vpW / 2f - margin;
        float halfH = vpH / 2f - margin;

        float scaleX = Math.Abs(dir.X) > 0.0001f ? halfW / Math.Abs(dir.X) : float.MaxValue;
        float scaleY = Math.Abs(dir.Y) > 0.0001f ? halfH / Math.Abs(dir.Y) : float.MaxValue;
        float t = Math.Min(scaleX, scaleY);

        Vector2 edgePos = center + dir * t;
        int ex = (int)Math.Clamp(edgePos.X, margin, Math.Max(margin, vpW - margin));
        int ey = (int)Math.Clamp(edgePos.Y, margin, Math.Max(margin, vpH - margin));

        // Mini portrait badge (24x24)
        int badgeSize = 24;
        int bx = ex - badgeSize / 2;
        int by = ey - badgeSize / 2;

        b.Draw(Game1.staminaRect, new Rectangle(bx - 2, by - 2, badgeSize + 4, badgeSize + 4), new Color(115, 75, 45) * 0.9f);
        if (npc.Portrait != null)
        {
            b.Draw(npc.Portrait, new Rectangle(bx, by, badgeSize, badgeSize), new Rectangle(0, 0, 64, 64), Color.White);
        }
        else
        {
            b.Draw(Game1.staminaRect, new Rectangle(bx, by, badgeSize, badgeSize), new Color(245, 224, 185));
        }

        // Discreet rotated pointer arrow offset slightly toward edge
        float angle = (float)Math.Atan2(dir.Y, dir.X);
        Vector2 arrowPos = new Vector2(ex, ey) + dir * 20f;
        // MouseCursors right-pointing arrow (365, 495, 12, 11)
        b.Draw(
            Game1.mouseCursors,
            arrowPos,
            new Rectangle(365, 495, 12, 11),
            Color.Gold,
            angle,
            new Vector2(6f, 5.5f),
            2.2f,
            SpriteEffects.None,
            0.95f);

        // Tile distance below badge
        int distTiles = (int)Math.Round(Vector2.Distance(Game1.player.Tile, npc.Tile));
        string distStr = $"{distTiles}t";
        Vector2 dSize = Game1.tinyFont.MeasureString(distStr);
        Vector2 dPos = new Vector2(ex - dSize.X / 2f, by + badgeSize + 4);
        b.DrawString(Game1.tinyFont, distStr, dPos + Vector2.One, Color.Black * 0.75f);
        b.DrawString(Game1.tinyFont, distStr, dPos, Color.White);
        return true;
    }
}
