using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.9.5 Aerial Camera & Rectangular Mini-Farm Zone Picker for independent Farmer grown children:
/// - Free aerial camera over Farm (zoom 0.55f..1.15f, WASD / Arrows / Left-Stick / Right-Drag / Android Mode Toggle pan).
/// - Click-and-drag rectangular selection with live per-tile green (valid) / red (blocked or over-cap) overlay and counter.
/// - Shows existing custom zone in translucent blue/gold so parents can adjust or relocate anytime.
/// - 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D, 100% PC / Gamepad / Android touch compatible.
/// - Guaranteed idempotent restoration of camera, zoom, HUD, location, and Farmer.CanMove on exit or emergency shutdown.
/// </summary>
public sealed class GrownChildFarmZoneMenu : IClickableMenu, IGrownChildAerialCameraMenu
{
    private const float MinZoom = 0.55f;
    private const float MaxZoom = 1.15f;
    private const float DefaultAerialZoom = 0.75f;
    private const float ZoomStep = 0.10f;
    private const int MinValidTiles = 4;

    private readonly Farmer _owner;
    private readonly GrownChildProfile _profile;
    private readonly GameLocation _targetLoc;
    private readonly string _targetLocLabel;
    private readonly bool _isTerritoryBoundsMode;
    private readonly bool _isInspectOnlyMode;
    private readonly bool _isRelocatingTerritory;
    private readonly List<(string Name, Rectangle Bounds)> _siblingTerritories = new();
    private readonly List<(string Label, Rectangle Bounds)> _ownedBuildingLabels = new();
    private readonly Rectangle _ownTerritoryRect;
    private readonly Rectangle _ownMiniFarmRect;
    private readonly Action<Rectangle, int>? _onConfirmed;
    private readonly Action? _onCleared;
    private readonly Action? _onCancelled;

    // Shared modular aerial camera session for 100% guaranteed restoration
    private readonly GrownChildAerialCameraSession _cameraSession;
    private bool _actionCommitted;

    // Live camera & interaction state
    private float _currentZoom;
    private bool _isPanMode; // Touch/Android friendly toggle: false = Select Rect, true = Pan Camera
    private bool _isDraggingSelection;
    private bool _isGamepadDraggingSelection;
    private bool _isDraggingPan;
    // Drag evaluation throttle (Android / large rectangles): ModEntry.CurrentTick based, 0 Game1.ticks
    private const ulong DragEvalThrottleTicks = 6UL;
    private ulong _lastSelectionEvalTick;
    private bool _selectionEvalPending;
    private Point _dragAnchorTile;
    private Point _dragCurrentTile;
    private Point _lastPanMousePx;
    private Point _hoverTile;

    // Evaluated selection state
    private Rectangle _selectedRect = Rectangle.Empty;
    private readonly List<(Point Tile, bool Valid, bool NeedsClearing)> _evaluatedTiles = new(128);
    private readonly HashSet<Point> _naturalClumpTiles = new();
    private int _validTileCount;
    private int _clearTileCount;

    // v9.0 Cached texts (resolved on layout / throttled evaluation only: 0 i18n or string allocations per frame)
    private string _topBarCounter = string.Empty;
    private string _pillCountText = string.Empty;
    private string _pillSubText = string.Empty;
    private bool _pillIsError;
    private string _lblCenter = string.Empty;
    private string _lblCancel = string.Empty;
    private string _lblClear = string.Empty;
    private string _lblConfirm = string.Empty;
    private string _lblModePan = string.Empty;
    private string _lblModeSelect = string.Empty;
    private string _lblExistingBadge = string.Empty;
    private string _zoomLabel = string.Empty;

    // v9.0 Mini color legend (selection modes only): green free / amber cleared into the Backpack / red blocked
    // v9.0.0 Crisp typography for the aerial overlays: 1.0 text on a solid, high-contrast dark backdrop
    private const float LegendTextScale = 1.0f;
    private const int LegendRowH = 30;
    private const int LegendSwatch = 18;
    private static readonly Color OverlayDarkBg = new Color(22, 16, 12) * 0.88f;
    private static readonly Color OverlayWarmText = new(255, 232, 138);
    private Rectangle _legendRect = Rectangle.Empty;
    private readonly string[] _legendLabels = new string[3];
    private int _legendRows;
    private static readonly Color TileFreeFill = new Color(52, 204, 84) * 0.44f;
    private static readonly Color TileFreeInner = new Color(186, 255, 198) * 0.55f;
    private static readonly Color TileClearFill = new Color(236, 168, 40) * 0.50f;
    private static readonly Color TileClearInner = new Color(255, 226, 150) * 0.60f;
    private static readonly Color TileBlockedFill = new Color(224, 58, 52) * 0.48f;
    private static readonly Color TileBlockedInner = new Color(255, 176, 170) * 0.55f;
    private string? _overlapSiblingName;
    private bool _hasOutsideTerritoryTiles;
    private bool _hasWarpTilesInSelection;
    private readonly Rectangle _existingRect;

    // Responsive UI layout rects
    private Rectangle _topBarRect;
    private Rectangle _bottomBarRect;
    private Rectangle _zoomOutBtn;
    private Rectangle _zoomInBtn;
    private Rectangle _zoomLabelRect;
    private Rectangle _modeToggleBtn;
    private Rectangle _centerBtn;
    private Rectangle _clearBtn;
    private Rectangle _cancelBtn;
    private Rectangle _confirmBtn;

    public GrownChildFarmZoneMenu(
        Farmer owner,
        GrownChildProfile profile,
        Action<Rectangle, int>? onConfirmed = null,
        Action? onCleared = null,
        Action? onCancelled = null,
        bool isTerritoryBoundsMode = false,
        bool isInspectOnlyMode = false,
        string? targetLocationName = null)
        : base(0, 0, Math.Max(1, Game1.uiViewport.Width), Math.Max(1, Game1.uiViewport.Height), showUpperRightCloseButton: false)
    {
        _owner = owner ?? Game1.player;
        _profile = profile;
        _isInspectOnlyMode = isInspectOnlyMode;
        _isTerritoryBoundsMode = !isInspectOnlyMode && isTerritoryBoundsMode;
        if (_isInspectOnlyMode)
            _isPanMode = true;

        // v8.4.0: explicit expansion map (map selector). Only honored in TerritoryBounds mode for a loaded map.
        GameLocation? explicitLoc = _isTerritoryBoundsMode && !string.IsNullOrWhiteSpace(targetLocationName)
            ? Game1.getLocationFromName(targetLocationName.Trim())
            : null;
        _isRelocatingTerritory = explicitLoc != null
            && !string.Equals(explicitLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);
        _targetLoc = explicitLoc
            ?? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile)
            ?? Game1.getFarm()
            ?? throw new InvalidOperationException("Target territory location is not loaded.");
        _targetLocLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(_targetLoc, _targetLoc.NameOrUniqueName ?? "Farm");
        _onConfirmed = onConfirmed;
        _onCleared = onCleared;
        _onCancelled = onCancelled;

        // Own bounds belong to the current territory map: never pre-select or draw them on another map
        _ownTerritoryRect = _isRelocatingTerritory ? Rectangle.Empty : (_profile.Territory?.GetBoundsRect() ?? Rectangle.Empty);
        _ownMiniFarmRect = _profile.GetCustomMiniFarmRect();

        // Snapshot sibling territory rectangles on the same map once (0 per-frame GC in draw)
        string targetLocName = _targetLoc.NameOrUniqueName ?? "Farm";
        var allProfiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < allProfiles.Count; i++)
        {
            var other = allProfiles[i];
            if (other == null || string.Equals(other.ChildNpcId, _profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(other.EffectiveTerritoryLocationName, targetLocName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (other.Territory != null && other.Territory.HasBounds)
            {
                Rectangle sRect = other.Territory.GetBoundsRect();
                if (sRect != Rectangle.Empty)
                    _siblingTerritories.Add((string.IsNullOrWhiteSpace(other.DisplayName) ? other.ChildNpcId : other.DisplayName, sRect));
            }
        }

        // Pre-capture owned building labels on this map once for inspect-only pill markers (0 per-frame GC in draw)
        if (_isInspectOnlyMode && _targetLoc.buildings != null)
        {
            var ownedBldgs = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(_profile, out _);
            for (int i = 0; i < ownedBldgs.Count; i++)
            {
                var b = ownedBldgs[i];
                if (b == null || !_targetLoc.buildings.Contains(b))
                    continue;
                string label = GrownChildEstateBuilderService.GetLocalizedBuildingName(b);
                Rectangle bRect = new(b.tileX.Value, b.tileY.Value, Math.Max(1, b.tilesWide.Value), Math.Max(1, b.tilesHigh.Value));
                _ownedBuildingLabels.Add((label, bRect));
            }
        }

        _existingRect = _isInspectOnlyMode
            ? Rectangle.Empty
            : (_isTerritoryBoundsMode
                ? _ownTerritoryRect
                : _ownMiniFarmRect);
        if (!_isInspectOnlyMode && _existingRect != Rectangle.Empty)
        {
            _selectedRect = _existingRect;
            RebuildSelectionEvaluation();
        }

        // Snapshot full camera & UI state via shared modular aerial camera session BEFORE modifying anything
        _cameraSession = new GrownChildAerialCameraSession(_owner, _targetLoc);

        // Determine initial focal tile (existing zone/bounds center -> cottage porch -> farmhouse/map center)
        Point focusTile = ResolveInitialFocusTile();
        _currentZoom = Math.Clamp(DefaultAerialZoom, MinZoom, MaxZoom);
        ApplyZoomAndCenterOnWorldPixel(_currentZoom, new Vector2(focusTile.X * 64f + 32f, focusTile.Y * 64f + 32f));

        RecalculateLayout();
    }

    private Point ResolveInitialFocusTile()
    {
        if (_existingRect != Rectangle.Empty)
            return new Point(_existingRect.X + _existingRect.Width / 2, _existingRect.Y + _existingRect.Height / 2);

        if (!_isTerritoryBoundsMode && _profile.Territory != null && _profile.Territory.HasBounds)
        {
            Rectangle tb = _profile.Territory.GetBoundsRect();
            return new Point(tb.X + tb.Width / 2, tb.Y + tb.Height / 2);
        }

        Point porch = _isRelocatingTerritory ? Point.Zero : GrownChildIndependenceService.GetCottageDoorExteriorTile(_profile);
        if (porch != Point.Zero)
            return new Point(porch.X, porch.Y + 2);

        if (_targetLoc is Farm mainFarm)
            return GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, _owner, null, _profile.SlotIndex);

        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;
        return new Point(mapW / 2, mapH / 2);
    }

    private Point ResolveHomeFocusTile()
    {
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(_profile);
        if (porch != Point.Zero)
            return new Point(porch.X, porch.Y + 2);

        if (_ownTerritoryRect != Rectangle.Empty)
            return new Point(_ownTerritoryRect.X + _ownTerritoryRect.Width / 2, _ownTerritoryRect.Y + _ownTerritoryRect.Height / 2);

        if (_ownMiniFarmRect != Rectangle.Empty)
            return new Point(_ownMiniFarmRect.X + _ownMiniFarmRect.Width / 2, _ownMiniFarmRect.Y + _ownMiniFarmRect.Height / 2);

        if (_targetLoc is Farm mainFarm)
            return GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, _owner, null, _profile.SlotIndex);

        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;
        return new Point(mapW / 2, mapH / 2);
    }

    private void CenterCameraOnHome()
    {
        Point homeTile = ResolveHomeFocusTile();
        Vector2 worldCenter = new(homeTile.X * 64f + 32f, homeTile.Y * 64f + 32f);
        Game1.viewport.X = (int)Math.Round(worldCenter.X - Game1.viewport.Width / 2f);
        Game1.viewport.Y = (int)Math.Round(worldCenter.Y - Game1.viewport.Height / 2f);
        ClampViewportToFarm();
        Game1.playSound("shwip");
    }

    private void ApplyZoomAndCenterOnWorldPixel(float newZoom, Vector2 worldCenterPixel)
    {
        _currentZoom = Math.Clamp((float)Math.Round(newZoom, 2), MinZoom, MaxZoom);
        _zoomLabel = $"{(int)Math.Round(_currentZoom * 100f)}%";
        _cameraSession.ApplyZoom(_currentZoom);

        Game1.viewport.X = (int)Math.Round(worldCenterPixel.X - Game1.viewport.Width / 2f);
        Game1.viewport.Y = (int)Math.Round(worldCenterPixel.Y - Game1.viewport.Height / 2f);
        ClampViewportToFarm();
        RecalculateLayout();
    }

    private void AdjustZoom(float delta)
    {
        Vector2 centerWorld = new(
            Game1.viewport.X + Game1.viewport.Width / 2f,
            Game1.viewport.Y + Game1.viewport.Height / 2f);
        float next = Math.Clamp(_currentZoom + delta, MinZoom, MaxZoom);
        if (Math.Abs(next - _currentZoom) < 0.005f)
            return;
        ApplyZoomAndCenterOnWorldPixel(next, centerWorld);
        Game1.playSound("shwip");
    }

    private void ClampViewportToFarm()
    {
        int mapW = (_targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80) * 64;
        int mapH = (_targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65) * 64;

        int maxX = Math.Max(0, mapW - Game1.viewport.Width);
        int maxY = Math.Max(0, mapH - Game1.viewport.Height);
        Game1.viewport.X = Math.Clamp(Game1.viewport.X, 0, maxX);
        Game1.viewport.Y = Math.Clamp(Game1.viewport.Y, 0, maxY);
    }

    private void PanViewportPixels(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
            return;
        Game1.viewport.X += dx;
        Game1.viewport.Y += dy;
        ClampViewportToFarm();
    }

    private Point GetWorldTileAtCurrentMouse()
    {
        int wx = Game1.viewport.X + Game1.getMouseX(ui_scale: false);
        int wy = Game1.viewport.Y + Game1.getMouseY(ui_scale: false);
        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;
        int tx = Math.Clamp((int)Math.Floor(wx / 64f), 0, mapW - 1);
        int ty = Math.Clamp((int)Math.Floor(wy / 64f), 0, mapH - 1);
        return new Point(tx, ty);
    }

    private void RecalculateLayout()
    {
        // Real uiViewport (Android / narrow screens / high uiScale): no hard 640 px minimum, 8 px notch-safe margin
        const int SafeMargin = 8;
        int vw = Math.Max(1, Game1.uiViewport.Width);
        int vh = Math.Max(1, Game1.uiViewport.Height);
        xPositionOnScreen = 0;
        yPositionOnScreen = 0;
        width = vw;
        height = vh;

        int barMarginX = Math.Clamp(vw / 32, SafeMargin, 36);
        int maxBarW = Math.Max(1, vw - barMarginX * 2);
        // v8.4.0 Banner fits its own text: max(title, subtitle) + padding, clamped to the UI viewport (never overflows)
        ResolveTopBarTexts(out _topBarTitle, out _topBarControls);
        _lblCenter = I18n.Get("grown_child.qol.btn.center_home");
        _lblCancel = I18n.Get("grown_child.farm_zone.btn_cancel");
        _lblClear = I18n.Get("grown_child.farm_zone.btn_clear");
        _lblConfirm = I18n.Get("grown_child.farm_zone.btn_confirm");
        _lblModePan = I18n.Get("grown_child.farm_zone.mode_pan");
        _lblModeSelect = I18n.Get("grown_child.farm_zone.mode_select");
        _lblExistingBadge = I18n.Get("grown_child.farm_zone.existing_badge");
        _zoomLabel = $"{(int)Math.Round(_currentZoom * 100f)}%";
        // v9.0.0 Crisp typography: both banner lines at 1.0; the banner auto-widens up to vw - 32 to hold them
        // (anything still longer is truncated cleanly with "..." instead of being shrunk).
        int wideBarW = Math.Max(1, vw - 32);
        float titleW = Game1.smallFont.MeasureString(_topBarTitle).X;
        float controlsW = Game1.smallFont.MeasureString(_topBarControls).X;
        int textW = (int)Math.Ceiling(Math.Max(titleW, controlsW)) + TopBarTextPadding * 2;
        int topW = Math.Clamp(Math.Max(Math.Min(920, maxBarW), textW), Math.Min(180, wideBarW), wideBarW);
        // Clean 2-line banner (title + controls) in every mode; the counter lives in the selection pill
        int topH = Math.Max(82, Game1.smallFont.LineSpacing * 2 + 30);
        _topBarRect = new Rectangle((vw - topW) / 2, Math.Max(SafeMargin, 12), topW, topH);
        _legendRect = Rectangle.Empty;
        _legendRows = 0;

        int botW = Math.Min(1200, wideBarW);
        int btnH = 48;
        int pad = 12;
        int gap = 8;

        // Measure every button first (label at 1.0 + 32 px) so the bottom bar wraps into 2 rows when one row does
        // not fit, instead of compressing the text
        int zoomBtnW = 48;
        int zoomLblW = (int)Math.Ceiling(Game1.smallFont.MeasureString("115%").X) + 16;
        int zoomGroupW = zoomBtnW + 4 + zoomLblW + 4 + zoomBtnW;
        int centerW = ButtonWidthFor(_lblCenter);

        if (_isInspectOnlyMode)
        {
            _modeToggleBtn = Rectangle.Empty;
            _clearBtn = Rectangle.Empty;
            _confirmBtn = Rectangle.Empty;

            int closeW = ButtonWidthFor(_lblCancel);
            bool inspectTwoRows = pad * 2 + zoomGroupW + gap * 2 + centerW + gap + closeW > botW;
            int inspectRowW = botW - pad * 2;
            if (inspectTwoRows && centerW + gap + closeW > inspectRowW)
            {
                int half = Math.Max(40, (inspectRowW - gap) / 2);
                centerW = half;
                closeW = half;
            }
            LayoutBottomBar(vw, vh, botW, btnH, gap, inspectTwoRows, out int rowTopY, out int rowBottomY);
            PlaceZoomGroup(pad, rowTopY, zoomBtnW, zoomLblW, btnH);
            _cancelBtn = new Rectangle(_bottomBarRect.Right - pad - closeW, rowBottomY, closeW, btnH);
            _centerBtn = new Rectangle(_cancelBtn.X - gap - centerW, rowBottomY, centerW, btnH);
            return;
        }

        string modeLongest = MeasureLonger(_lblModeSelect, _lblModePan);
        int modeW = ButtonWidthFor(modeLongest);
        int leftGroupW = zoomGroupW + gap + 4 + modeW;

        // Right controls: [Center Home] [Clear / Auto] [Cancel] [Confirm Area], each sized from its 1.0 label
        int confirmW = ButtonWidthFor(_lblConfirm);
        int cancelW = ButtonWidthFor(_lblCancel);
        int clearW = ButtonWidthFor(_lblClear);
        int totalRight = confirmW + cancelW + clearW + centerW + gap * 3;

        int oneRowRightAvail = botW - pad * 2 - leftGroupW - gap - 4;
        bool twoRows = totalRight > oneRowRightAvail;
        int rightAvail = twoRows ? Math.Max(1, botW - pad * 2) : oneRowRightAvail;

        if (totalRight > rightAvail)
        {
            // Last resort on very narrow phones only: share the row proportionally (labels then truncate with "...")
            float scale = rightAvail / (float)totalRight;
            confirmW = Math.Max(36, (int)(confirmW * scale));
            cancelW = Math.Max(36, (int)(cancelW * scale));
            clearW = Math.Max(36, (int)(clearW * scale));
            centerW = Math.Max(36, rightAvail - confirmW - cancelW - clearW - gap * 3);
        }

        LayoutBottomBar(vw, vh, botW, btnH, gap, twoRows, out int topRowY, out int bottomRowY);
        PlaceZoomGroup(pad, topRowY, zoomBtnW, zoomLblW, btnH);
        _modeToggleBtn = new Rectangle(_zoomInBtn.Right + gap + 4, topRowY, modeW, btnH);

        _confirmBtn = new Rectangle(_bottomBarRect.Right - pad - confirmW, bottomRowY, confirmW, btnH);
        _cancelBtn = new Rectangle(_confirmBtn.X - gap - cancelW, bottomRowY, cancelW, btnH);
        _clearBtn = new Rectangle(_cancelBtn.X - gap - clearW, bottomRowY, clearW, btnH);
        _centerBtn = new Rectangle(_clearBtn.X - gap - centerW, bottomRowY, centerW, btnH);

        LayoutLegend(vw);
    }

    /// <summary>
    /// v9.0 Compact 3-color legend in the bottom-left corner just above the control bar (2 rows in mini-farm mode,
    /// where tiles are never cleared). Skipped when the viewport is too short to keep it clear of both bars.
    /// </summary>
    private void LayoutLegend(int vw)
    {
        _legendRows = _isTerritoryBoundsMode ? 3 : 2;
        _legendLabels[0] = I18n.Get("grown_child.farm_zone.legend.free");
        _legendLabels[1] = _isTerritoryBoundsMode ? I18n.Get("grown_child.farm_zone.legend.clear") : I18n.Get("grown_child.farm_zone.legend.blocked");
        _legendLabels[2] = _isTerritoryBoundsMode ? I18n.Get("grown_child.farm_zone.legend.blocked") : string.Empty;

        float maxTextW = 0f;
        for (int i = 0; i < _legendRows; i++)
            maxTextW = Math.Max(maxTextW, Game1.smallFont.MeasureString(_legendLabels[i]).X * LegendTextScale);

        int legendW = Math.Min(Math.Max(1, vw - 16), (int)Math.Ceiling(maxTextW) + LegendSwatch + 34);
        int legendH = _legendRows * LegendRowH + 12;
        int legendX = Math.Max(8, _bottomBarRect.X);
        int legendY = _bottomBarRect.Y - legendH - 8;
        _legendRect = legendY >= _topBarRect.Bottom + 8
            ? new Rectangle(legendX, legendY, legendW, legendH)
            : Rectangle.Empty;
    }

    /// <summary>
    /// Places the bottom bar (1 row: 68 px, 2 rows: 124 px) inside the notch-safe margin and returns the Y of
    /// the zoom/mode row and of the action row (identical in 1-row mode).
    /// </summary>
    private void LayoutBottomBar(int vw, int vh, int botW, int btnH, int gap, bool twoRows, out int firstRowY, out int secondRowY)
    {
        int botH = twoRows ? btnH * 2 + gap + 20 : 68;
        int botY = Math.Max(_topBarRect.Bottom + 8, vh - botH - 12);
        _bottomBarRect = new Rectangle((vw - botW) / 2, botY, botW, botH);
        if (twoRows)
        {
            firstRowY = _bottomBarRect.Y + 10;
            secondRowY = firstRowY + btnH + gap;
        }
        else
        {
            firstRowY = _bottomBarRect.Y + (_bottomBarRect.Height - btnH) / 2;
            secondRowY = firstRowY;
        }
    }

    private void PlaceZoomGroup(int pad, int rowY, int zoomBtnW, int zoomLblW, int btnH)
    {
        _zoomOutBtn = new Rectangle(_bottomBarRect.X + pad, rowY, zoomBtnW, btnH);
        _zoomLabelRect = new Rectangle(_zoomOutBtn.Right + 4, rowY, zoomLblW, btnH);
        _zoomInBtn = new Rectangle(_zoomLabelRect.Right + 4, rowY, zoomBtnW, btnH);
    }

    /// <summary>v9.0.0 Button width that holds its label at a crisp 1.0 scale (label width + 32 px).</summary>
    private static int ButtonWidthFor(string label)
    {
        return Math.Max(48, (int)Math.Ceiling(Game1.smallFont.MeasureString(label ?? string.Empty).X) + 32);
    }

    private static string MeasureLonger(string a, string b)
    {
        return Game1.smallFont.MeasureString(a).X >= Game1.smallFont.MeasureString(b).X ? a : b;
    }

    private bool IsInsideUiBars(int uiX, int uiY)
    {
        return _topBarRect.Contains(uiX, uiY) || _bottomBarRect.Contains(uiX, uiY)
            || (_legendRect != Rectangle.Empty && _legendRect.Contains(uiX, uiY));
    }

    private bool IsTileInsideAnySiblingTerritory(Point tile)
    {
        for (int i = 0; i < _siblingTerritories.Count; i++)
        {
            if (_siblingTerritories[i].Bounds.Contains(tile))
                return true;
        }
        return false;
    }

    private void RebuildSelectionEvaluation()
    {
        _selectionEvalPending = false;
        _lastSelectionEvalTick = ModEntry.CurrentTick;
        _evaluatedTiles.Clear();
        _validTileCount = 0;
        _clearTileCount = 0;
        _overlapSiblingName = null;
        _hasOutsideTerritoryTiles = false;
        _hasWarpTilesInSelection = false;

        if (_selectedRect == Rectangle.Empty || _selectedRect.Width <= 0 || _selectedRect.Height <= 0)
        {
            RebuildCounterTexts();
            return;
        }

        GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
            _targetLoc.NameOrUniqueName,
            _selectedRect,
            _profile.ChildNpcId,
            out _overlapSiblingName);

        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;

        int minX = Math.Clamp(_selectedRect.X, 0, mapW - 1);
        int minY = Math.Clamp(_selectedRect.Y, 0, mapH - 1);
        int maxX = Math.Clamp(_selectedRect.Right - 1, minX, mapW - 1);
        int maxY = Math.Clamp(_selectedRect.Bottom - 1, minY, mapH - 1);

        bool hasOwnTerritoryBounds = !_isTerritoryBoundsMode && _profile.Territory != null && _profile.Territory.HasBounds;

        // v9.0 Natural stump / log / boulder clumps touching the selection, marked once per evaluation (not per tile)
        _naturalClumpTiles.Clear();
        if (_isTerritoryBoundsMode && _targetLoc.resourceClumps != null)
        {
            for (int i = 0; i < _targetLoc.resourceClumps.Count; i++)
            {
                var rc = _targetLoc.resourceClumps[i];
                if (rc == null || !IsNaturalClumpId(rc.parentSheetIndex.Value))
                    continue;
                Rectangle rcRect = new((int)rc.Tile.X, (int)rc.Tile.Y, Math.Max(1, rc.width.Value), Math.Max(1, rc.height.Value));
                if (!rcRect.Intersects(_selectedRect))
                    continue;
                for (int cy = rcRect.Top; cy < rcRect.Bottom; cy++)
                    for (int cx = rcRect.Left; cx < rcRect.Right; cx++)
                        _naturalClumpTiles.Add(new Point(cx, cy));
            }
        }

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                Point pt = new(x, y);
                bool hitsSibling = IsTileInsideAnySiblingTerritory(pt);
                bool tileOk;
                bool needsClearing = false;
                if (_isTerritoryBoundsMode)
                {
                    // Natural obstacles are allowed (the child clears them); water, cliffs, buildings, warps are not
                    tileOk = !hitsSibling && GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(_targetLoc, x, y);
                    if (!_hasWarpTilesInSelection && GrownChildTerritoryHelper.IsWarpOrDoorTile(_targetLoc, x, y))
                        _hasWarpTilesInSelection = true;
                    // Amber: a natural obstacle the child will clear into the Backpack before building
                    if (tileOk && IsNaturalObstacleTile(pt))
                    {
                        needsClearing = true;
                        _clearTileCount++;
                    }
                }
                else
                {
                    bool insideOwn = !hasOwnTerritoryBounds || GrownChildTerritoryHelper.IsTileInsideTerritory(_profile, pt);
                    if (!insideOwn)
                        _hasOutsideTerritoryTiles = true;
                    tileOk = !hitsSibling
                        && insideOwn
                        && GrownChildMiniFarmService.IsTileValidForMiniFarmZonePreview(_targetLoc, new Vector2(x, y), _profile.ChildNpcId);
                }

                if (tileOk)
                    _validTileCount++;

                _evaluatedTiles.Add((pt, tileOk, needsClearing));
            }
        }

        RebuildCounterTexts();
    }

    private static bool IsNaturalClumpId(int id) => id is 600 or 602 or 672; // large stump, hollow log, boulder

    /// <summary>
    /// v9.0 Amber preview tile: weeds / twigs / plain stones, wild choppable trees or natural clumps that the child
    /// clears into their Backpack (same player-safe rules as the zone preparation director). Evaluation-time only.
    /// </summary>
    private bool IsNaturalObstacleTile(Point pt)
    {
        if (_naturalClumpTiles.Contains(pt))
            return true;
        Vector2 tile = new(pt.X, pt.Y);
        if (_targetLoc.objects.TryGetValue(tile, out var obj) && obj != null)
            return GrownChildMiniFarmService.IsClearableNaturalFarmDebris(_targetLoc, tile, obj, out _, out _);
        if (_targetLoc.terrainFeatures.TryGetValue(tile, out var tf) && tf is StardewValley.TerrainFeatures.Tree)
            return GrownChildMiniFarmService.IsChoppableWildZoneTree(_targetLoc, tile, out _);
        return false;
    }

    /// <summary>
    /// v9.0 Live counter texts (banner line + selection pill), rebuilt together with the throttled evaluation so draw()
    /// never touches i18n or builds strings.
    /// </summary>
    private void RebuildCounterTexts()
    {
        if (_isInspectOnlyMode || _selectedRect == Rectangle.Empty)
        {
            _topBarCounter = string.Empty;
            _pillCountText = string.Empty;
            _pillSubText = string.Empty;
            _pillIsError = false;
            return;
        }

        _topBarCounter = _isTerritoryBoundsMode
            ? I18n.Get("grown_child.farm_zone.live_counter", new
            {
                w = _selectedRect.Width.ToString(),
                h = _selectedRect.Height.ToString(),
                valid = _validTileCount.ToString(),
                clear = _clearTileCount.ToString()
            })
            : I18n.Get("grown_child.farm_zone.counter_unlimited", new
            {
                w = _selectedRect.Width.ToString(),
                h = _selectedRect.Height.ToString(),
                valid = _validTileCount.ToString()
            });
        _pillCountText = _topBarCounter;

        bool hasOverlap = !string.IsNullOrEmpty(_overlapSiblingName);
        bool tooSmall = _validTileCount < MinValidTiles;
        bool warpBlocked = _isTerritoryBoundsMode && _hasWarpTilesInSelection;
        _pillSubText = hasOverlap
            ? I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = _overlapSiblingName! })
            : (tooSmall
                ? I18n.Get("grown_child.farm_zone.need_min_tiles")
                : (warpBlocked
                    ? I18n.Get("grown_child.territory.warp_blocked")
                    : (_hasOutsideTerritoryTiles ? I18n.Get("grown_child.territory.outside_bounds_warn") : string.Empty)));
        _pillIsError = hasOverlap || tooSmall || warpBlocked;
    }

    private void UpdateSelectionFromDrag(Point anchor, Point current, bool immediate = false)
    {
        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;

        int x1 = Math.Clamp(Math.Min(anchor.X, current.X), 0, mapW - 1);
        int y1 = Math.Clamp(Math.Min(anchor.Y, current.Y), 0, mapH - 1);
        int x2 = Math.Clamp(Math.Max(anchor.X, current.X), 0, mapW - 1);
        int y2 = Math.Clamp(Math.Max(anchor.Y, current.Y), 0, mapH - 1);

        Rectangle next = new(x1, y1, x2 - x1 + 1, y2 - y1 + 1);
        if (next != _selectedRect)
        {
            _selectedRect = next;
            // Android / large rects: while a drag is in progress re-evaluate at most once every 6 ticks;
            // drag start, drag end and confirm always evaluate immediately.
            ulong now = ModEntry.CurrentTick;
            if (immediate || !_isDraggingSelection || now < _lastSelectionEvalTick || now - _lastSelectionEvalTick >= DragEvalThrottleTicks)
                RebuildSelectionEvaluation();
            else
                _selectionEvalPending = true;
        }
        else if (immediate)
        {
            FlushPendingSelectionEvaluation();
        }
    }

    public void EnsureCameraRestored()
    {
        _isDraggingSelection = false;
        _isGamepadDraggingSelection = false;
        _isDraggingPan = false;
        _cameraSession.Restore();
    }

    protected override void cleanupBeforeExit()
    {
        EnsureCameraRestored();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        EnsureCameraRestored();
        base.emergencyShutDown();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        if (_cameraSession.IsRestored)
            return;
        ClampViewportToFarm();
        RecalculateLayout();
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (direction > 0) AdjustZoom(ZoomStep);
        else if (direction < 0) AdjustZoom(-ZoomStep);
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape)
        {
            CancelAndClose();
            return;
        }
        if (key == Keys.OemPlus || key == Keys.Add)
        {
            AdjustZoom(ZoomStep);
            return;
        }
        if (key == Keys.OemMinus || key == Keys.Subtract)
        {
            AdjustZoom(-ZoomStep);
            return;
        }
        if (!_isInspectOnlyMode && key == Keys.Enter)
        {
            FlushPendingSelectionEvaluation();
            if (_validTileCount >= MinValidTiles && _selectedRect != Rectangle.Empty)
            {
                ConfirmAndClose();
                return;
            }
        }
    }

    public override void receiveGamePadButton(Buttons b)
    {
        switch (b)
        {
            case Buttons.B:
                CancelAndClose();
                return;
            case Buttons.LeftTrigger:
                AdjustZoom(-ZoomStep);
                return;
            case Buttons.RightTrigger:
                AdjustZoom(ZoomStep);
                return;
            case Buttons.Y:
                if (_isInspectOnlyMode)
                {
                    CenterCameraOnHome();
                    return;
                }
                _isPanMode = !_isPanMode;
                _isDraggingSelection = false;
                _isGamepadDraggingSelection = false;
                _isDraggingPan = false;
                Game1.playSound("shwip");
                return;
            case Buttons.X:
                if (_isInspectOnlyMode)
                    return;
                ClearToAutoAndClose();
                return;
            case Buttons.Start:
                if (_isInspectOnlyMode)
                    return;
                FlushPendingSelectionEvaluation();
                if (_validTileCount >= MinValidTiles && _selectedRect != Rectangle.Empty)
                    ConfirmAndClose();
                else
                    Game1.playSound("cancel");
                return;
            case Buttons.A:
                if (!_isInspectOnlyMode && !_isPanMode)
                {
                    Point cur = GetWorldTileAtCurrentMouse();
                    if (!_isDraggingSelection)
                    {
                        _isDraggingSelection = true;
                        _isGamepadDraggingSelection = true;
                        _dragAnchorTile = cur;
                        _dragCurrentTile = cur;
                        UpdateSelectionFromDrag(_dragAnchorTile, _dragCurrentTile, immediate: true);
                        Game1.playSound("dwop");
                    }
                    else
                    {
                        _dragCurrentTile = cur;
                        UpdateSelectionFromDrag(_dragAnchorTile, _dragCurrentTile, immediate: true);
                        _isDraggingSelection = false;
                        _isGamepadDraggingSelection = false;
                        Game1.playSound("smallSelect");
                    }
                }
                return;
        }
        base.receiveGamePadButton(b);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_zoomOutBtn.Contains(x, y))
        {
            AdjustZoom(-ZoomStep);
            return;
        }
        if (_zoomInBtn.Contains(x, y))
        {
            AdjustZoom(ZoomStep);
            return;
        }
        if (_centerBtn != Rectangle.Empty && _centerBtn.Contains(x, y))
        {
            CenterCameraOnHome();
            return;
        }
        if (!_isInspectOnlyMode && _modeToggleBtn != Rectangle.Empty && _modeToggleBtn.Contains(x, y))
        {
            _isPanMode = !_isPanMode;
            _isDraggingSelection = false;
            _isGamepadDraggingSelection = false;
            _isDraggingPan = false;
            Game1.playSound("shwip");
            return;
        }
        if (!_isInspectOnlyMode && _clearBtn != Rectangle.Empty && _clearBtn.Contains(x, y))
        {
            ClearToAutoAndClose();
            return;
        }
        if (_cancelBtn.Contains(x, y))
        {
            CancelAndClose();
            return;
        }
        if (!_isInspectOnlyMode && _confirmBtn != Rectangle.Empty && _confirmBtn.Contains(x, y))
        {
            FlushPendingSelectionEvaluation();
            if (_selectedRect != Rectangle.Empty && _validTileCount >= MinValidTiles)
                ConfirmAndClose();
            else
                Game1.playSound("cancel");
            return;
        }

        if (IsInsideUiBars(x, y))
            return;

        if (_isInspectOnlyMode || _isPanMode)
        {
            _isDraggingPan = true;
            _lastPanMousePx = new Point(Game1.getMouseX(ui_scale: false), Game1.getMouseY(ui_scale: false));
            return;
        }

        // Start rectangular selection drag on Farm
        _isDraggingSelection = true;
        _isGamepadDraggingSelection = false;
        _dragAnchorTile = GetWorldTileAtCurrentMouse();
        _dragCurrentTile = _dragAnchorTile;
        UpdateSelectionFromDrag(_dragAnchorTile, _dragCurrentTile, immediate: true);
        Game1.playSound("dwop");
    }

    public override void leftClickHeld(int x, int y)
    {
        if (_isDraggingPan)
        {
            int mx = Game1.getMouseX(ui_scale: false);
            int my = Game1.getMouseY(ui_scale: false);
            int dx = _lastPanMousePx.X - mx;
            int dy = _lastPanMousePx.Y - my;
            _lastPanMousePx = new Point(mx, my);
            PanViewportPixels(dx, dy);
            return;
        }

        if (_isDraggingSelection)
        {
            Point cur = GetWorldTileAtCurrentMouse();
            if (cur != _dragCurrentTile)
            {
                _dragCurrentTile = cur;
                UpdateSelectionFromDrag(_dragAnchorTile, _dragCurrentTile);
            }
        }
    }

    public override void releaseLeftClick(int x, int y)
    {
        _isDraggingSelection = false;
        _isGamepadDraggingSelection = false;
        _isDraggingPan = false;
        // Drag released: the final rectangle is evaluated right away (never left on a throttled snapshot)
        FlushPendingSelectionEvaluation();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (IsInsideUiBars(x, y))
            return;

        _isDraggingPan = true;
        _lastPanMousePx = new Point(Game1.getMouseX(ui_scale: false), Game1.getMouseY(ui_scale: false));
    }

    public override void update(GameTime time)
    {
        base.update(time);

        // Smooth camera pan via WASD, Arrow keys, or Gamepad left thumbstick (GameTime-driven, 0 Game1.ticks)
        float dtScale = Math.Clamp((float)time.ElapsedGameTime.TotalSeconds * 60f, 0.25f, 3.0f);
        float panSpeed = (16f / Math.Max(0.5f, _currentZoom)) * dtScale;

        KeyboardState kb = Game1.GetKeyboardState();
        float moveX = 0f;
        float moveY = 0f;

        if (kb.IsKeyDown(Keys.W) || kb.IsKeyDown(Keys.Up) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveUpButton))
            moveY -= 1f;
        if (kb.IsKeyDown(Keys.S) || kb.IsKeyDown(Keys.Down) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveDownButton))
            moveY += 1f;
        if (kb.IsKeyDown(Keys.A) || kb.IsKeyDown(Keys.Left) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveLeftButton))
            moveX -= 1f;
        if (kb.IsKeyDown(Keys.D) || kb.IsKeyDown(Keys.Right) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveRightButton))
            moveX += 1f;

        if (Game1.options.gamepadControls)
        {
            GamePadState pad = Game1.input.GetGamePadState();
            if (Math.Abs(pad.ThumbSticks.Left.X) > 0.2f)
                moveX += pad.ThumbSticks.Left.X;
            if (Math.Abs(pad.ThumbSticks.Left.Y) > 0.2f)
                moveY -= pad.ThumbSticks.Left.Y;

            // D-Pad pans the camera too (digital, full speed); never stacks beyond one unit per axis with the stick
            if (pad.DPad.Left == ButtonState.Pressed)
                moveX = Math.Min(moveX, 0f) - 1f;
            if (pad.DPad.Right == ButtonState.Pressed)
                moveX = Math.Max(moveX, 0f) + 1f;
            if (pad.DPad.Up == ButtonState.Pressed)
                moveY = Math.Min(moveY, 0f) - 1f;
            if (pad.DPad.Down == ButtonState.Pressed)
                moveY = Math.Max(moveY, 0f) + 1f;
            moveX = Math.Clamp(moveX, -2f, 2f);
            moveY = Math.Clamp(moveY, -2f, 2f);
        }

        if (Math.Abs(moveX) > 0.01f || Math.Abs(moveY) > 0.01f)
        {
            PanViewportPixels((int)Math.Round(moveX * panSpeed), (int)Math.Round(moveY * panSpeed));
        }

        // Right-mouse drag panning in PC mode + release stuck drags if mouse buttons were released outside window
        MouseState ms = Game1.input.GetMouseState();
        if (ms.RightButton == ButtonState.Pressed && _isDraggingPan)
        {
            int mx = Game1.getMouseX(ui_scale: false);
            int my = Game1.getMouseY(ui_scale: false);
            int dx = _lastPanMousePx.X - mx;
            int dy = _lastPanMousePx.Y - my;
            _lastPanMousePx = new Point(mx, my);
            PanViewportPixels(dx, dy);
        }
        else if (_isDraggingPan && ms.RightButton == ButtonState.Released && (!_isPanMode || ms.LeftButton == ButtonState.Released))
        {
            _isDraggingPan = false;
        }

        if (_isDraggingSelection && !_isGamepadDraggingSelection && ms.LeftButton == ButtonState.Released)
        {
            _isDraggingSelection = false;
        }

        // Track hovered Farm tile for live highlight (and live Gamepad A-drag expansion!)
        _hoverTile = GetWorldTileAtCurrentMouse();
        if (_isDraggingSelection && _hoverTile != _dragCurrentTile)
        {
            _dragCurrentTile = _hoverTile;
            UpdateSelectionFromDrag(_dragAnchorTile, _dragCurrentTile);
        }

        // Throttled drag evaluation: catch up every 6 ticks while dragging, immediately once the drag ends
        if (_selectionEvalPending)
        {
            ulong now = ModEntry.CurrentTick;
            if (!_isDraggingSelection || now < _lastSelectionEvalTick || now - _lastSelectionEvalTick >= DragEvalThrottleTicks)
                RebuildSelectionEvaluation();
        }
    }

    private void FlushPendingSelectionEvaluation()
    {
        if (_selectionEvalPending)
            RebuildSelectionEvaluation();
    }

    private bool IsAuthorizedOwner()
    {
        return _profile != null
            && (_profile.OwnerFarmerId == _owner.UniqueMultiplayerID
                || (!Game1.IsMultiplayer && Context.IsMainPlayer));
    }

    /// <summary>
    /// v9.0.0 Hotfix: the exact child this camera was opened for (by ChildNpcId), re-read from the registry so a Co-op
    /// profile resync while the menu was open can never commit the zone to a stale or different profile instance.
    /// </summary>
    private GrownChildProfile ResolveLiveProfile()
    {
        return GrownChildRegistryService.Instance.TryGetProfile(_profile.ChildNpcId, out var live) && live != null
            ? live
            : _profile;
    }

    private void ConfirmAndClose()
    {
        if (_actionCommitted)
            return;
        if (!IsAuthorizedOwner())
        {
            Game1.playSound("cancel");
            CancelAndClose();
            return;
        }

        // Re-evaluate live tiles before confirming so Co-op world changes while menu was open are respected
        RebuildSelectionEvaluation();
        if (_selectedRect == Rectangle.Empty || _validTileCount < MinValidTiles)
        {
            Game1.playSound("cancel");
            return;
        }

        // A territory may never swallow a map warp / door (it would block exits and commute routes)
        if (_isTerritoryBoundsMode && _hasWarpTilesInSelection)
        {
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HUDMessage(I18n.Get("grown_child.territory.warp_blocked"), HUDMessage.error_type));
            return;
        }

        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                _targetLoc.NameOrUniqueName,
                _selectedRect,
                _profile.ChildNpcId,
                out string? conflictSibling))
        {
            _overlapSiblingName = conflictSibling;
            RebuildCounterTexts();
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HUDMessage(
                I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = conflictSibling ?? string.Empty }),
                HUDMessage.error_type));
            return;
        }

        _actionCommitted = true;
        Rectangle chosen = _selectedRect;
        int validCount = _validTileCount;
        // v9.0 Satisfying sparkle for territory / move confirmations; mini-farm zones keep the classic coin
        Game1.playSound(_isTerritoryBoundsMode ? "shiny4" : "coin");

        // Restore Game1.currentLocation BEFORE firing local feedback so indoor children match Game1.currentLocation!
        exitThisMenuNoSound();

        GrownChildProfile liveProfile = ResolveLiveProfile();
        if (_isTerritoryBoundsMode)
        {
            GrownChildIndependenceService.Instance.ApplyTerritoryBoundsAssignment(
                liveProfile,
                chosen,
                clear: false,
                actingFarmer: _owner,
                showLocalFeedback: true,
                targetLocationName: _isRelocatingTerritory ? _targetLoc.NameOrUniqueName : null);
        }
        else
        {
            GrownChildMiniFarmService.Instance.ApplyMiniFarmZoneAssignment(
                liveProfile,
                chosen,
                clear: false,
                markPrompted: true,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }

        try
        {
            _onConfirmed?.Invoke(chosen, validCount);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][ZoneMenu] onConfirmed callback failed: {ex.Message}", LogLevel.Warn);
        }
    }

    private void ClearToAutoAndClose()
    {
        if (_actionCommitted)
            return;
        if (!IsAuthorizedOwner())
        {
            Game1.playSound("cancel");
            CancelAndClose();
            return;
        }

        _actionCommitted = true;
        Game1.playSound("shwip");

        // Restore Game1.currentLocation BEFORE firing local feedback so indoor children match Game1.currentLocation!
        exitThisMenuNoSound();

        GrownChildProfile liveProfile = ResolveLiveProfile();
        if (_isTerritoryBoundsMode)
        {
            GrownChildIndependenceService.Instance.ApplyTerritoryBoundsAssignment(
                liveProfile,
                Rectangle.Empty,
                clear: true,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }
        else
        {
            GrownChildMiniFarmService.Instance.ApplyMiniFarmZoneAssignment(
                liveProfile,
                Rectangle.Empty,
                clear: true,
                markPrompted: true,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }

        try
        {
            _onCleared?.Invoke();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][ZoneMenu] onCleared callback failed: {ex.Message}", LogLevel.Warn);
        }
    }

    private void CancelAndClose()
    {
        if (_actionCommitted)
            return;
        _actionCommitted = true;
        Game1.playSound("bigDeSelect");
        exitThisMenuNoSound();
        try
        {
            _onCancelled?.Invoke();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][ZoneMenu] onCancelled callback failed: {ex.Message}", LogLevel.Warn);
        }
    }

    public override void draw(SpriteBatch b)
    {
        int mx = Game1.getMouseX(ui_scale: true);
        int my = Game1.getMouseY(ui_scale: true);

        // 0A. Sibling territories on the same map (distinct soft orange/red shading + sibling name pill)
        for (int i = 0; i < _siblingTerritories.Count; i++)
        {
            var (sibName, sibRect) = _siblingTerritories[i];
            DrawWorldRectOverlay(b, sibRect, new Color(236, 112, 54) * 0.30f, new Color(255, 138, 72) * 0.92f, borderPx: 3);
            Rectangle sibUi = WorldRectToUiRect(sibRect);
            Vector2 sSz = Game1.smallFont.MeasureString(sibName);
            int sx = sibUi.X + Math.Max(0, (sibUi.Width - (int)sSz.X) / 2);
            int sy = Math.Clamp(sibUi.Y + 6, _topBarRect.Bottom + 6, Math.Max(_topBarRect.Bottom + 6, _bottomBarRect.Y - (int)sSz.Y - 12));
            DrawPillLabel(b, sibName, new Point(sx, sy), new Color(132, 46, 22) * 0.90f, Color.White);
        }

        // 0B. Own territory boundary frame (cyan) in mini-farm edit mode or inspect-only mode
        if ((_isInspectOnlyMode || !_isTerritoryBoundsMode) && _ownTerritoryRect != Rectangle.Empty)
        {
            DrawWorldRectOverlay(b, _ownTerritoryRect, new Color(84, 212, 224) * 0.12f, new Color(112, 232, 246) * 0.92f, borderPx: 3);
        }

        // 0C. Inspect-only mode: soft green mini-farm zone + crisp pill markers over every owned estate building!
        if (_isInspectOnlyMode)
        {
            if (_ownMiniFarmRect != Rectangle.Empty)
            {
                DrawWorldRectOverlay(b, _ownMiniFarmRect, new Color(64, 208, 96) * 0.22f, new Color(138, 246, 158) * 0.92f, borderPx: 3);
            }

            for (int i = 0; i < _ownedBuildingLabels.Count; i++)
            {
                var (bLabel, bRect) = _ownedBuildingLabels[i];
                Rectangle bUi = WorldRectToUiRect(bRect);
                DrawRectBorder(b, bUi, new Color(255, 228, 118) * 0.90f, 2);
                Vector2 lSz = Game1.smallFont.MeasureString(bLabel);
                int lx = bUi.X + (bUi.Width - (int)lSz.X) / 2;
                int ly = Math.Clamp(bUi.Y - (int)lSz.Y - 8, _topBarRect.Bottom + 6, Math.Max(_topBarRect.Bottom + 6, _bottomBarRect.Y - (int)lSz.Y - 10));
                DrawPillLabel(b, bLabel, new Point(lx, ly), new Color(32, 64, 108) * 0.92f, Color.White);
            }
        }

        // 1. Existing custom zone/territory preview (blue/gold) if present and different from active selection
        if (!_isInspectOnlyMode && _existingRect != Rectangle.Empty && _existingRect != _selectedRect)
        {
            DrawWorldRectOverlay(b, _existingRect, new Color(64, 152, 232) * 0.28f, new Color(255, 214, 78) * 0.92f, borderPx: 3);
            Rectangle badgeRect = WorldRectToUiRect(_existingRect);
            string badge = _lblExistingBadge;
            Vector2 bSz = Game1.smallFont.MeasureString(badge);
            int bx = badgeRect.X + Math.Max(0, (badgeRect.Width - (int)bSz.X) / 2);
            int by = Math.Max(_topBarRect.Bottom + 6, badgeRect.Y - (int)bSz.Y - 8);
            DrawPillLabel(b, badge, new Point(bx, by), new Color(34, 62, 108) * 0.90f, Color.White);
        }

        // 2. Live per-tile selection overlay (viewport-culled for 60 FPS on large 30x20+ rectangles!)
        if (_selectedRect != Rectangle.Empty && _evaluatedTiles.Count > 0)
        {
            int visMinX = Math.Max(0, Game1.viewport.X / 64 - 1);
            int visMinY = Math.Max(0, Game1.viewport.Y / 64 - 1);
            int visMaxX = (Game1.viewport.X + Game1.viewport.Width) / 64 + 1;
            int visMaxY = (Game1.viewport.Y + Game1.viewport.Height) / 64 + 1;

            for (int i = 0; i < _evaluatedTiles.Count; i++)
            {
                var (tile, valid, needsClearing) = _evaluatedTiles[i];
                if (tile.X < visMinX || tile.X > visMaxX || tile.Y < visMinY || tile.Y > visMaxY)
                    continue;

                Rectangle r = WorldTileToUiRect(tile.X, tile.Y);
                Color fill = !valid ? TileBlockedFill : (needsClearing ? TileClearFill : TileFreeFill);
                Color inner = !valid ? TileBlockedInner : (needsClearing ? TileClearInner : TileFreeInner);
                b.Draw(Game1.staminaRect, r, fill);
                DrawRectBorder(b, r, inner, 1);
            }

            Rectangle selUi = WorldRectToUiRect(_selectedRect);
            Color outerBorder = (_validTileCount >= MinValidTiles && string.IsNullOrEmpty(_overlapSiblingName))
                ? new Color(255, 234, 96)
                : new Color(255, 108, 92);
            DrawRectBorder(b, selUi, outerBorder, 3);
        }
        else if (!_isInspectOnlyMode && !IsInsideUiBars(mx, my) && !_isPanMode)
        {
            // Subtle hover tile cursor preview before dragging
            Rectangle hRect = WorldTileToUiRect(_hoverTile.X, _hoverTile.Y);
            bool hoverValid = _isTerritoryBoundsMode
                ? (!IsTileInsideAnySiblingTerritory(_hoverTile) && GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(_targetLoc, _hoverTile.X, _hoverTile.Y))
                : (!IsTileInsideAnySiblingTerritory(_hoverTile)
                    && GrownChildTerritoryHelper.IsTileInsideTerritory(_profile, _hoverTile)
                    && GrownChildMiniFarmService.IsTileValidForMiniFarmZonePreview(_targetLoc, _hoverTile.ToVector2(), _profile.ChildNpcId));
            b.Draw(Game1.staminaRect, hRect, (hoverValid ? new Color(92, 224, 118) : new Color(230, 82, 74)) * 0.32f);
            DrawRectBorder(b, hRect, Color.White * 0.85f, 2);
        }

        // 3. Top Header Bar
        DrawTopHeaderBar(b);

        // 4. Live Counter Pill near selection / cursor (always strictly between top & bottom bars)
        if (!_isInspectOnlyMode && _selectedRect != Rectangle.Empty)
        {
            DrawSelectionCounterPill(b);
        }

        // 5. Bottom Control Bar
        DrawBottomControlBar(b, mx, my);

        // 6. v9.0 Mini color legend (selection modes only)
        if (!_isInspectOnlyMode && _legendRect != Rectangle.Empty)
            DrawLegend(b);

        drawMouse(b);
    }

    private void DrawLegend(SpriteBatch b)
    {
        // v9.0.0 Crisp typography: solid dark backdrop, white labels at 1.0, whole-pixel rows (RowH 30, swatch 18)
        b.Draw(Game1.staminaRect, _legendRect, OverlayDarkBg);
        DrawRectBorder(b, _legendRect, new Color(255, 236, 196) * 0.55f, 1);
        int textOffY = Math.Max(0, (LegendRowH - Game1.smallFont.LineSpacing) / 2);
        for (int i = 0; i < _legendRows; i++)
        {
            Color swatch = i == 0
                ? new Color(52, 204, 84)
                : (_isTerritoryBoundsMode && i == 1 ? new Color(236, 168, 40) : new Color(224, 58, 52));
            int rowY = _legendRect.Y + 6 + i * LegendRowH;
            Rectangle sw = new(_legendRect.X + 8, rowY + (LegendRowH - LegendSwatch) / 2, LegendSwatch, LegendSwatch);
            b.Draw(Game1.staminaRect, sw, swatch);
            DrawRectBorder(b, sw, Color.White * 0.8f, 1);
            GrownChildUiText.Draw(b, _legendLabels[i], Game1.smallFont, new Vector2(sw.Right + 10, rowY + textOffY), Color.White, LegendTextScale);
        }
    }

    private const int TopBarTextPadding = 24;
    private string _topBarTitle = string.Empty;
    private string _topBarControls = string.Empty;

    private void ResolveTopBarTexts(out string title, out string controls)
    {
        title = _isInspectOnlyMode
            ? I18n.Get("grown_child.qol.inspect.title", new { childName = _profile.DisplayName, location = _targetLocLabel })
            : (_isTerritoryBoundsMode
                ? I18n.Get("grown_child.territory.picker_title", new { childName = _profile.DisplayName, location = _targetLocLabel })
                : I18n.Get("grown_child.farm_zone.title", new { childName = _profile.DisplayName }));
        controls = _isInspectOnlyMode
            ? I18n.Get("grown_child.qol.inspect.subtitle")
            : (_isTerritoryBoundsMode
                ? I18n.Get("grown_child.territory.picker_controls")
                : I18n.Get("grown_child.farm_zone.controls"));
    }

    private void DrawTopHeaderBar(SpriteBatch b)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _topBarRect.X, _topBarRect.Y, _topBarRect.Width, _topBarRect.Height,
            new Color(250, 238, 210) * 0.96f, 1f, drawShadow: true);

        // Texts are resolved once per layout (no per-frame i18n / string allocations)
        // v9.0.0 Crisp typography: 2 lines at 1.0 with clean vertical padding (truncated with "..." if still too long)
        float maxW = Math.Max(120f, _topBarRect.Width - TopBarTextPadding * 2f);
        int lineH = Game1.smallFont.LineSpacing;
        int firstY = _topBarRect.Y + Math.Max(10, (_topBarRect.Height - lineH * 2 - 4) / 2);
        DrawCenteredFittedText(b, _topBarTitle, Game1.smallFont, _topBarRect.Center.X, firstY, maxW, new Color(76, 38, 16));
        DrawCenteredFittedText(b, _topBarControls, Game1.smallFont, _topBarRect.Center.X, firstY + lineH + 4, maxW, new Color(96, 64, 34));
        // v9.0.0 Hotfix: the live "WxH - X usable - Y to clear" counter lives only in the dark selection pill below
        // (the old 3rd banner line overflowed the banner and duplicated that pill).
    }

    private void DrawSelectionCounterPill(SpriteBatch b)
    {
        // Texts cached by RebuildCounterTexts (0 i18n / string allocations per frame)
        string countText = _pillCountText;
        string subText = _pillSubText;
        bool showWarning = !string.IsNullOrEmpty(subText);
        bool isError = _pillIsError;

        // v9.0.0 Crisp typography: count + warning at 1.0 on a solid dark, high-contrast backdrop
        int lineH = Game1.smallFont.LineSpacing;
        Vector2 sz1 = Game1.smallFont.MeasureString(countText);
        Vector2 sz2 = showWarning ? Game1.smallFont.MeasureString(subText) : Vector2.Zero;
        int pillW = Math.Min(Game1.uiViewport.Width - 32, (int)Math.Ceiling(Math.Max(sz1.X, sz2.X)) + 32);
        int pillH = showWarning ? lineH * 2 + 18 : lineH + 14;

        Rectangle selUi = WorldRectToUiRect(_selectedRect);
        int px = Math.Clamp(selUi.Center.X - pillW / 2, 16, Math.Max(16, Game1.uiViewport.Width - pillW - 16));
        int py = selUi.Y - pillH - 10;
        if (py < _topBarRect.Bottom + 8)
            py = selUi.Bottom + 10;
        if (py + pillH > _bottomBarRect.Y - 8)
            py = _topBarRect.Bottom + 10;

        Rectangle pillRect = new(px, py, pillW, pillH);
        Color border = isError ? new Color(255, 148, 128) : new Color(168, 246, 178);
        b.Draw(Game1.staminaRect, pillRect, OverlayDarkBg);
        DrawRectBorder(b, pillRect, border, 2);

        DrawCenteredFittedText(b, countText, Game1.smallFont, pillRect.Center.X, pillRect.Y + 7, pillW - 16, isError ? new Color(255, 196, 184) : Color.White);
        if (showWarning)
        {
            DrawCenteredFittedText(b, subText, Game1.smallFont, pillRect.Center.X, pillRect.Y + 9 + lineH, pillW - 16, OverlayWarmText);
        }
    }

    private void DrawBottomControlBar(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _bottomBarRect.X, _bottomBarRect.Y, _bottomBarRect.Width, _bottomBarRect.Height,
            new Color(248, 234, 204) * 0.97f, 1f, drawShadow: true);

        DrawNativeButton(b, _zoomOutBtn, "-", new Color(238, 224, 192), enabled: _currentZoom > MinZoom + 0.01f, bold: true, mx, my);
        DrawNativeButton(b, _zoomInBtn, "+", new Color(238, 224, 192), enabled: _currentZoom < MaxZoom - 0.01f, bold: true, mx, my);

        DrawCenteredFittedText(b, _zoomLabel, Game1.smallFont, _zoomLabelRect.Center.X, _zoomLabelRect.Y + (_zoomLabelRect.Height - Game1.smallFont.LineSpacing) / 2 + 1, _zoomLabelRect.Width, new Color(76, 38, 16));

        if (_centerBtn != Rectangle.Empty)
            DrawNativeButton(b, _centerBtn, _lblCenter, new Color(214, 232, 250), enabled: true, bold: false, mx, my);

        if (_isInspectOnlyMode)
        {
            DrawNativeButton(b, _cancelBtn, _lblCancel, new Color(244, 208, 200), enabled: true, bold: true, mx, my);
            return;
        }

        string modeLabel = _isPanMode ? _lblModePan : _lblModeSelect;
        Color modeTint = _isPanMode ? new Color(206, 232, 255) : new Color(214, 246, 206);
        DrawNativeButton(b, _modeToggleBtn, modeLabel, modeTint, enabled: true, bold: true, mx, my);

        DrawNativeButton(b, _clearBtn, _lblClear, new Color(252, 230, 178), enabled: true, bold: false, mx, my);
        DrawNativeButton(b, _cancelBtn, _lblCancel, new Color(244, 208, 200), enabled: true, bold: false, mx, my);

        bool canConfirm = _validTileCount >= MinValidTiles && _selectedRect != Rectangle.Empty && string.IsNullOrEmpty(_overlapSiblingName);
        DrawNativeButton(b, _confirmBtn, _lblConfirm,
            canConfirm ? new Color(188, 240, 176) : new Color(208, 202, 192),
            enabled: canConfirm, bold: true, mx, my);
    }

    private static Rectangle WorldTileToUiRect(int tileX, int tileY)
    {
        Vector2 tl = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2(tileX * 64f, tileY * 64f)));
        Vector2 br = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2((tileX + 1) * 64f, (tileY + 1) * 64f)));
        int x0 = (int)Math.Floor(tl.X);
        int y0 = (int)Math.Floor(tl.Y);
        int w = Math.Max(1, (int)Math.Ceiling(br.X) - x0);
        int h = Math.Max(1, (int)Math.Ceiling(br.Y) - y0);
        return new Rectangle(x0, y0, w, h);
    }

    private static Rectangle WorldRectToUiRect(Rectangle worldTileRect)
    {
        Vector2 tl = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2(worldTileRect.X * 64f, worldTileRect.Y * 64f)));
        Vector2 br = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2(worldTileRect.Right * 64f, worldTileRect.Bottom * 64f)));
        int x0 = (int)Math.Floor(tl.X);
        int y0 = (int)Math.Floor(tl.Y);
        int w = Math.Max(1, (int)Math.Ceiling(br.X) - x0);
        int h = Math.Max(1, (int)Math.Ceiling(br.Y) - y0);
        return new Rectangle(x0, y0, w, h);
    }

    private static void DrawWorldRectOverlay(SpriteBatch b, Rectangle worldTileRect, Color fill, Color border, int borderPx)
    {
        Rectangle r = WorldRectToUiRect(worldTileRect);
        b.Draw(Game1.staminaRect, r, fill);
        DrawRectBorder(b, r, border, borderPx);
    }

    private static void DrawRectBorder(SpriteBatch b, Rectangle r, Color color, int thickness)
    {
        int t = Math.Max(1, thickness);
        b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, r.Width, t), color);
        b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Bottom - t, r.Width, t), color);
        b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, t, r.Height), color);
        b.Draw(Game1.staminaRect, new Rectangle(r.Right - t, r.Y, t, r.Height), color);
    }

    private static void DrawPillLabel(SpriteBatch b, string text, Point pos, Color bg, Color fg)
    {
        // v9.0.0 Crisp typography: world labels (sibling / building / current-zone badges) at 1.0, whole pixels
        Vector2 sz = Game1.smallFont.MeasureString(text);
        Rectangle r = new(pos.X - 8, pos.Y - 3, (int)Math.Ceiling(sz.X) + 16, (int)Math.Ceiling(sz.Y) + 6);
        b.Draw(Game1.staminaRect, r, bg);
        GrownChildUiText.Draw(b, text, Game1.smallFont, new Vector2(pos.X, pos.Y), fg, 1.0f);
    }

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool enabled, bool bold, int mx, int my)
    {
        bool hovered = enabled && rect.Contains(mx, my);
        Color boxTint = !enabled
            ? tint * 0.85f
            : (hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);

        // v9.0.0 Crisp typography: buttons are sized from their 1.0 label; only the narrow-phone fallback truncates
        float maxW = Math.Max(20f, rect.Width - 18f);
        float rawW = Game1.smallFont.MeasureString(label).X;
        float scale = rawW > maxW ? Math.Clamp(maxW / rawW, CrispFloor, 1.0f) : 1.0f;
        string fitted = rawW * scale > maxW ? TruncateToWidth(label, Game1.smallFont, maxW / scale) : label;
        Vector2 sz = Game1.smallFont.MeasureString(fitted) * scale;
        Vector2 pos = new((float)Math.Round(rect.X + (rect.Width - sz.X) / 2f), (float)Math.Round(rect.Y + (rect.Height - sz.Y) / 2f + 1f));
        Color textCol = !enabled ? new Color(128, 118, 108) : (bold ? new Color(62, 30, 12) : Game1.textColor);
        GrownChildUiText.Draw(b, fitted, Game1.smallFont, pos, textCol, scale);
    }

    /// <summary>
    /// v9.0.0 Crisp typography: 1.0 on PC / Deck (0.90 floor only below 640 px); text that still does not fit is
    /// truncated cleanly with "..." (cached), and the position is snapped to whole pixels.
    /// </summary>
    private static void DrawCenteredFittedText(SpriteBatch b, string text, SpriteFont font, int centerX, int y, float maxWidth, Color color)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f)
            return;
        float rawW = font.MeasureString(text).X;
        float scale = rawW > maxWidth ? Math.Clamp(maxWidth / rawW, CrispFloor, 1.0f) : 1.0f;
        string fitted = rawW * scale > maxWidth ? TruncateToWidth(text, font, maxWidth / scale) : text;
        float finalW = font.MeasureString(fitted).X * scale;
        GrownChildUiText.Draw(b, fitted, font, new Vector2((float)Math.Round(centerX - finalW / 2f), y), color, scale);
    }

    private static float CrispFloor => Game1.uiViewport.Width < 640 ? 0.90f : 1.0f;

    private static readonly Dictionary<(string Text, int Width, SpriteFont Font), string> _truncateCache = new();

    internal static void ClearStaticTextCaches() => _truncateCache.Clear();

    /// <summary>v9.0.0 Clean "..." truncation, cached by (text, width, font): steady-state frames allocate nothing.</summary>
    private static string TruncateToWidth(string text, SpriteFont font, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f) return string.Empty;
        if (font.MeasureString(text).X <= maxWidth) return text;
        var key = (text, (int)maxWidth, font);
        if (_truncateCache.TryGetValue(key, out string? cached))
            return cached;

        const string ell = "...";
        string result;
        float ellW = font.MeasureString(ell).X;
        if (ellW >= maxWidth)
        {
            result = ell;
        }
        else
        {
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (font.MeasureString(text.Substring(0, mid).TrimEnd()).X + ellW <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            result = lo > 0 ? text.Substring(0, lo).TrimEnd() + ell : ell;
        }

        if (_truncateCache.Count >= 256)
            _truncateCache.Clear();
        _truncateCache[key] = result;
        return result;
    }
}
