using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.2.0 Aerial Camera, Multi-Zone Color Planner & Rectangular Mini-Farm Zone Picker for independent grown children:
/// - Free aerial camera over any unlocked territory map (zoom 0.55f..1.15f, WASD / Arrows / Left-Stick / Right-Drag / Android Mode Toggle pan).
/// - In Territory Bounds mode: paint multiple colored zones (Green Crops, Amber Ranch, Blue Buildings, Purple Workshop),
///   erase individual zones (Erase tool or quick right-click), and inspect the protected house-entrance safety margin.
/// - Retrocompatible: if no colored zones are painted, preserves the classic general territory rectangle.
/// - 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D, 0 MeasureString/parseText/LINQ in draw(), smallFont strictly 1.0f.
/// - Guaranteed idempotent restoration of camera, zoom, HUD, location, and Farmer.CanMove on exit or emergency shutdown.
/// </summary>
public sealed class GrownChildFarmZoneMenu : IClickableMenu, IGrownChildAerialCameraMenu
{
    private const float MinZoom = 0.55f;
    private const float MaxZoom = 1.15f;
    private const float DefaultAerialZoom = 0.75f;
    private const float ZoomStep = 0.10f;
    private const int MinValidTiles = 4;
    private const string BrushErase = "erase";

    private readonly struct PreMeasuredText
    {
        public readonly string Text;
        public readonly Vector2 Size;

        public PreMeasuredText(string text, Vector2 size)
        {
            Text = text;
            Size = size;
        }
    }

    private readonly Farmer _owner;
    private readonly GrownChildProfile _profile;
    private readonly GameLocation _targetLoc;
    private readonly string _targetLocLabel;
    private readonly bool _targetIsBuildable;
    private readonly bool _isTerritoryBoundsMode;
    private readonly bool _isInspectOnlyMode;
    private readonly bool _isRelocatingTerritory;
    private readonly List<(string Name, Rectangle Bounds)> _siblingTerritories = new();
    private readonly List<PreMeasuredText> _siblingMeasured = new();
    private readonly List<(string Label, Rectangle Bounds)> _ownedBuildingLabels = new();
    private readonly List<PreMeasuredText> _buildingMeasured = new();
    private readonly List<Rectangle> _entranceMarginRects = new();
    private readonly Rectangle _ownTerritoryRect;
    private readonly Rectangle _ownMiniFarmRect;
    private readonly Action<Rectangle, int>? _onConfirmed;
    private readonly Action? _onCleared;
    private readonly Action? _onCancelled;

    // v9.2.0/v9.2.1 Multi-zone color planner state
    private readonly List<TerritoryColoredZone> _coloredZones = new();
    /// <summary>v9.3.10 (A3h): saved zones that cannot be shown on this map (Ranch / Buildings on a non-buildable map).</summary>
    private readonly List<TerritoryColoredZone> _preservedHiddenZones = new();
    private string _activeBrush = TerritoryColoredZone.KindCrops;
    private int _coloredZonesValidTiles;
    private string? _coloredZonesOverlapSibling;
    private bool _coloredZonesHaveWarp;
    private bool _rightClickTracking;
    private bool _rightClickMoved;
    private Point _rightClickStartRawPx;
    private Point _rightClickDownTile;

    // v9.2.1 Internal transient notice rendered in the status pill (visible even while HUD is hidden!)
    private const ulong TransientNoticeDurationTicks = 210UL;
    private const ulong GamepadClearArmTicks = 180UL;
    private string _transientNoticeText = string.Empty;
    private ulong _transientNoticeUntilTick;
    private bool _transientNoticeIsError;
    private ulong _gamepadClearArmedUntilTick;
    private bool _isCompactLayout;

    // Shared modular aerial camera session for 100% guaranteed restoration
    private readonly GrownChildAerialCameraSession _cameraSession;
    private bool _actionCommitted;

    // Live camera & interaction state
    private float _currentZoom;
    private bool _isPanMode; // Touch/Android friendly toggle: false = Select/Paint, true = Pan Camera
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
    private Point _cachedHoverTile = new(int.MinValue, int.MinValue);
    private bool _cachedHoverTileValid;

    // Evaluated selection state (active drag or legacy single rectangle)
    private Rectangle _selectedRect = Rectangle.Empty;
    private readonly List<(Point Tile, bool Valid, bool NeedsClearing)> _evaluatedTiles = new(128);
    private readonly HashSet<Point> _naturalClumpTiles = new();
    private int _validTileCount;
    private int _clearTileCount;

    // Cached pre-measured texts (resolved on layout / throttled evaluation only: 0 MeasureString or i18n in draw())
    private string _topBarTitle = string.Empty;
    private string _topBarControls = string.Empty;
    private PreMeasuredText _topBarTitleFitted;
    private PreMeasuredText _topBarControlsFitted;
    private PreMeasuredText _pillCountFitted;
    private PreMeasuredText _pillSubFitted;
    private int _pillW;
    private int _pillH;
    private bool _pillIsError;
    private bool _pillHasWarning;
    private bool _pillVisible;

    private string _lblCenter = string.Empty;
    private string _lblCancel = string.Empty;
    private string _lblClear = string.Empty;
    private string _lblConfirm = string.Empty;
    private string _lblModePan = string.Empty;
    private string _lblModeSelect = string.Empty;
    private string _lblExistingBadge = string.Empty;
    private PreMeasuredText _existingBadgeMeasured;
    private PreMeasuredText _zoomLabelMeasured;
    private PreMeasuredText _btnZoomOutMeasured;
    private PreMeasuredText _btnZoomInMeasured;
    private PreMeasuredText _btnCenterMeasured;
    private PreMeasuredText _btnModePanMeasured;
    private PreMeasuredText _btnModeSelectMeasured;
    private PreMeasuredText _btnClearMeasured;
    private PreMeasuredText _btnCancelMeasured;
    private PreMeasuredText _btnConfirmMeasured;

    // v9.2.0 Zone palette labels & pre-measured texts
    private string _lblZoneCrops = string.Empty;
    private string _lblZoneRanch = string.Empty;
    private string _lblZoneBuildings = string.Empty;
    private string _lblZoneArtisan = string.Empty;
    private string _lblZoneErase = string.Empty;
    private string _lblZoneClearAll = string.Empty;
    private PreMeasuredText _btnPaletteCropsMeasured;
    private PreMeasuredText _btnPaletteRanchMeasured;
    private PreMeasuredText _btnPaletteBuildingsMeasured;
    private PreMeasuredText _btnPaletteArtisanMeasured;
    private PreMeasuredText _btnPaletteEraseMeasured;
    private PreMeasuredText _btnPaletteClearAllMeasured;
    private PreMeasuredText _tagCropsMeasured;
    private PreMeasuredText _tagRanchMeasured;
    private PreMeasuredText _tagBuildingsMeasured;
    private PreMeasuredText _tagArtisanMeasured;
    private PreMeasuredText _tagEntranceMarginMeasured;
    private PreMeasuredText _tipNonBuildableMeasured;

    // v9.0 Mini color legend (selection modes only): green free / amber cleared into the Backpack / red blocked
    private const float LegendTextScale = 1.0f;
    private const int LegendRowH = 30;
    private const int LegendSwatch = 18;
    private const int TopBarTextPadding = 24;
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

    // v9.2.0 Colored zone visual palette (distinct, color-blind-friendly contrast)
    private static readonly Color ZoneCropsSwatch = new(52, 198, 92);
    private static readonly Color ZoneCropsFill = new Color(52, 198, 92) * 0.28f;
    private static readonly Color ZoneCropsBorder = new Color(128, 252, 156) * 0.96f;
    private static readonly Color ZoneCropsBadgeBg = new Color(22, 92, 42) * 0.92f;

    private static readonly Color ZoneRanchSwatch = new(238, 174, 48);
    private static readonly Color ZoneRanchFill = new Color(238, 174, 48) * 0.28f;
    private static readonly Color ZoneRanchBorder = new Color(255, 218, 112) * 0.96f;
    private static readonly Color ZoneRanchBadgeBg = new Color(120, 78, 16) * 0.92f;

    private static readonly Color ZoneBuildingsSwatch = new(64, 152, 236);
    private static readonly Color ZoneBuildingsFill = new Color(64, 152, 236) * 0.28f;
    private static readonly Color ZoneBuildingsBorder = new Color(138, 204, 255) * 0.96f;
    private static readonly Color ZoneBuildingsBadgeBg = new Color(24, 66, 118) * 0.92f;

    private static readonly Color ZoneArtisanSwatch = new(168, 98, 232);
    private static readonly Color ZoneArtisanFill = new Color(168, 98, 232) * 0.28f;
    private static readonly Color ZoneArtisanBorder = new Color(214, 168, 255) * 0.96f;
    private static readonly Color ZoneArtisanBadgeBg = new Color(76, 36, 118) * 0.92f;

    private static readonly Color EntranceMarginFill = new Color(246, 226, 152) * 0.16f;
    private static readonly Color EntranceMarginBorder = new Color(246, 226, 152) * 0.72f;
    private static readonly Color EntranceMarginBadgeBg = new Color(64, 52, 26) * 0.88f;

    private string? _overlapSiblingName;
    private bool _hasOutsideTerritoryTiles;
    private bool _hasWarpTilesInSelection;
    private readonly Rectangle _existingRect;

    // Responsive UI layout rects
    private Rectangle _topBarRect;
    private Rectangle _paletteBarRect = Rectangle.Empty;
    private Rectangle _btnPaletteCrops = Rectangle.Empty;
    private Rectangle _btnPaletteRanch = Rectangle.Empty;
    private Rectangle _btnPaletteBuildings = Rectangle.Empty;
    private Rectangle _btnPaletteArtisan = Rectangle.Empty;
    private Rectangle _btnPaletteErase = Rectangle.Empty;
    private Rectangle _btnPaletteClearAll = Rectangle.Empty;
    private Rectangle _bottomBarRect;
    private Rectangle _zoomOutBtn;
    private Rectangle _zoomInBtn;
    private Rectangle _zoomLabelRect;
    private Rectangle _modeToggleBtn;
    private Rectangle _centerBtn;
    private Rectangle _clearBtn;
    private Rectangle _cancelBtn;
    private Rectangle _confirmBtn;

    private int TopContentBottom => _paletteBarRect != Rectangle.Empty ? _paletteBarRect.Bottom : _topBarRect.Bottom;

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
        GameLocation? resolvedTerritory = explicitLoc ?? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        // v9.3.10 (A3h): when the territory map cannot be resolved the Farm is shown only as a fresh destination: the
        // bounds / zones saved for the other map are never loaded (nor re-saved) against the Farm's tiles.
        if (resolvedTerritory == null
            && !string.Equals(profile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase))
        {
            _isRelocatingTerritory = true;
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][FarmZone] Territory map '{profile.EffectiveTerritoryLocationName}' of '{profile.DisplayName}' is not loaded; opening the Farm as a new destination without its saved zones.",
                StardewModdingAPI.LogLevel.Warn);
        }
        _targetLoc = resolvedTerritory
            ?? Game1.getFarm()
            ?? throw new InvalidOperationException("Target territory location is not loaded.");
        _targetLocLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(_targetLoc, _targetLoc.NameOrUniqueName ?? "Farm");
        _targetIsBuildable = _targetLoc.IsBuildableLocation();
        _onConfirmed = onConfirmed;
        _onCleared = onCleared;
        _onCancelled = onCancelled;

        // Pick a smart default brush for the child's vocation and map capabilities
        if (_isTerritoryBoundsMode)
        {
            if (_profile.IsRancher)
                _activeBrush = _targetIsBuildable ? TerritoryColoredZone.KindRanch : TerritoryColoredZone.KindArtisan;
            else
                _activeBrush = TerritoryColoredZone.KindCrops;
        }

        // Own bounds belong to the current territory map: never pre-select or draw them on another map
        _ownTerritoryRect = _isRelocatingTerritory ? Rectangle.Empty : (_profile.Territory?.GetBoundsRect() ?? Rectangle.Empty);
        _ownMiniFarmRect = _profile.GetCustomMiniFarmRect();

        // v9.2.0 Load existing colored zones (both edit mode on same map and inspect-only mode)
        if (!_isRelocatingTerritory && (_isTerritoryBoundsMode || _isInspectOnlyMode)
            && _profile.Territory?.ColoredZones != null && _profile.Territory.ColoredZones.Count > 0)
        {
            for (int i = 0; i < _profile.Territory.ColoredZones.Count && _coloredZones.Count < ChildTerritoryData.MaxColoredZones; i++)
            {
                var z = _profile.Territory.ColoredZones[i];
                if (z == null || z.Width <= 0 || z.Height <= 0)
                    continue;
                string kind = TerritoryColoredZone.NormalizeKind(z.Kind);
                if (!_targetIsBuildable && (kind == TerritoryColoredZone.KindRanch || kind == TerritoryColoredZone.KindBuildings))
                {
                    // v9.3.10 (A3h): not editable on a non-buildable map, but never silently dropped on confirm
                    _preservedHiddenZones.Add(z.Clone());
                    continue;
                }
                _coloredZones.Add(z.Clone());
            }
        }

        // v9.2.0 Snapshot protected house entrance + mailbox safety margin rects once (0 per-frame work in draw)
        if (_isTerritoryBoundsMode || _isInspectOnlyMode || !_isRelocatingTerritory)
        {
            var safetyRects = GrownChildTerritoryHelper.GetHouseEntranceSafetyRects(_targetLoc, _profile);
            for (int i = 0; i < safetyRects.Count; i++)
                _entranceMarginRects.Add(safetyRects[i]);
        }

        // Snapshot sibling territory rectangles zone-by-zone on the same map once (0 per-frame GC in draw)
        string targetLocName = _targetLoc.NameOrUniqueName ?? "Farm";
        var allProfiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < allProfiles.Count; i++)
        {
            var other = allProfiles[i];
            if (other == null || string.Equals(other.ChildNpcId, _profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(other.EffectiveTerritoryLocationName, targetLocName, StringComparison.OrdinalIgnoreCase))
                continue;
            var sibRects = GrownChildTerritoryHelper.GetEffectiveTerritoryRects(other, includeCustomMiniFarm: true);
            if (sibRects.Count > 0)
            {
                string sName = string.IsNullOrWhiteSpace(other.DisplayName) ? other.ChildNpcId : other.DisplayName;
                for (int ri = 0; ri < sibRects.Count; ri++)
                {
                    Rectangle sRect = sibRects[ri];
                    if (sRect != Rectangle.Empty)
                        _siblingTerritories.Add((sName, sRect));
                }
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
                ? (_coloredZones.Count > 0 ? Rectangle.Empty : _ownTerritoryRect)
                : _ownMiniFarmRect);

        // Snapshot full camera & UI state via shared modular aerial camera session BEFORE modifying anything
        _cameraSession = new GrownChildAerialCameraSession(_owner, _targetLoc);

        // Determine initial focal tile (existing zone/bounds center -> cottage porch -> farmhouse/map center)
        Point focusTile = ResolveInitialFocusTile();
        _currentZoom = Math.Clamp(DefaultAerialZoom, MinZoom, MaxZoom);
        ApplyZoomAndCenterOnWorldPixel(_currentZoom, new Vector2(focusTile.X * 64f + 32f, focusTile.Y * 64f + 32f));

        if (_isTerritoryBoundsMode && _coloredZones.Count > 0)
        {
            RebuildColoredZonesSummary();
        }
        else if (!_isInspectOnlyMode && _existingRect != Rectangle.Empty)
        {
            _selectedRect = _existingRect;
            RebuildSelectionEvaluation();
        }

        RecalculateLayout();
    }

    private Point ResolveInitialFocusTile()
    {
        if (_coloredZones.Count > 0)
        {
            Rectangle bb = GrownChildTerritoryHelper.ComputeBoundingRect(_coloredZones);
            if (bb != Rectangle.Empty)
                return new Point(bb.X + bb.Width / 2, bb.Y + bb.Height / 2);
        }

        if (_existingRect != Rectangle.Empty)
            return new Point(_existingRect.X + _existingRect.Width / 2, _existingRect.Y + _existingRect.Height / 2);

        if (!_isTerritoryBoundsMode && _profile.Territory != null && _profile.Territory.HasBounds)
        {
            Rectangle tb = _profile.Territory.GetBoundsRect();
            return new Point(tb.X + tb.Width / 2, tb.Y + tb.Height / 2);
        }

        Point porch = !_isRelocatingTerritory && GrownChildTerritoryHelper.IsHomeExteriorOnLocation(_profile, _targetLoc)
            ? GrownChildIndependenceService.GetCottageDoorExteriorTile(_profile)
            : Point.Zero;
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
        Point porch = !_isRelocatingTerritory && GrownChildTerritoryHelper.IsHomeExteriorOnLocation(_profile, _targetLoc)
            ? GrownChildIndependenceService.GetCottageDoorExteriorTile(_profile)
            : Point.Zero;
        if (porch != Point.Zero)
            return new Point(porch.X, porch.Y + 2);

        if (_coloredZones.Count > 0)
        {
            Rectangle bb = GrownChildTerritoryHelper.ComputeBoundingRect(_coloredZones);
            if (bb != Rectangle.Empty)
                return new Point(bb.X + bb.Width / 2, bb.Y + bb.Height / 2);
        }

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
        string zTxt = $"{(int)Math.Round(_currentZoom * 100f)}%";
        _zoomLabelMeasured = MeasureText(zTxt);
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

    private static PreMeasuredText MeasureText(string text)
    {
        string safe = text ?? string.Empty;
        return new PreMeasuredText(safe, string.IsNullOrEmpty(safe) ? Vector2.Zero : Game1.smallFont.MeasureString(safe));
    }

    private static PreMeasuredText FitTextForWidth(string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f)
            return new PreMeasuredText(string.Empty, Vector2.Zero);
        string fitted = TruncateToWidth(text, Game1.smallFont, maxWidth);
        return new PreMeasuredText(fitted, string.IsNullOrEmpty(fitted) ? Vector2.Zero : Game1.smallFont.MeasureString(fitted));
    }

    private void RecalculateLayout()
    {
        const int SafeMargin = 8;
        int vw = Math.Max(1, Game1.uiViewport.Width);
        int vh = Math.Max(1, Game1.uiViewport.Height);
        xPositionOnScreen = 0;
        yPositionOnScreen = 0;
        width = vw;
        height = vh;

        int barMarginX = Math.Clamp(vw / 32, SafeMargin, 36);
        int maxBarW = Math.Max(1, vw - barMarginX * 2);

        ResolveTopBarTexts(out _topBarTitle, out _topBarControls);
        _lblCenter = I18n.Get("grown_child.qol.btn.center_home");
        _lblCancel = I18n.Get("grown_child.farm_zone.btn_cancel");
        _lblClear = I18n.Get("grown_child.farm_zone.btn_clear");
        _lblConfirm = I18n.Get("grown_child.farm_zone.btn_confirm");
        _lblModePan = I18n.Get("grown_child.farm_zone.mode_pan");
        _lblModeSelect = I18n.Get("grown_child.farm_zone.mode_select");
        _lblExistingBadge = I18n.Get("grown_child.farm_zone.existing_badge");
        _existingBadgeMeasured = MeasureText(_lblExistingBadge);
        _zoomLabelMeasured = MeasureText($"{(int)Math.Round(_currentZoom * 100f)}%");

        // Pre-measure static world pills once per layout (0 MeasureString in draw())
        _siblingMeasured.Clear();
        for (int i = 0; i < _siblingTerritories.Count; i++)
            _siblingMeasured.Add(MeasureText(_siblingTerritories[i].Name));

        _buildingMeasured.Clear();
        for (int i = 0; i < _ownedBuildingLabels.Count; i++)
            _buildingMeasured.Add(MeasureText(_ownedBuildingLabels[i].Label));

        _lblZoneCrops = I18n.Get("grown_child.territory.zones.crops");
        _lblZoneRanch = I18n.Get("grown_child.territory.zones.ranch");
        _lblZoneBuildings = I18n.Get("grown_child.territory.zones.buildings");
        _lblZoneArtisan = I18n.Get("grown_child.territory.zones.artisan");
        _lblZoneErase = I18n.Get("grown_child.territory.zones.erase");
        _lblZoneClearAll = I18n.Get("grown_child.territory.zones.clear_all");
        _tagCropsMeasured = MeasureText(_lblZoneCrops);
        _tagRanchMeasured = MeasureText(_lblZoneRanch);
        _tagBuildingsMeasured = MeasureText(_lblZoneBuildings);
        _tagArtisanMeasured = MeasureText(_lblZoneArtisan);
        _tagEntranceMarginMeasured = MeasureText(I18n.Get("grown_child.territory.zones.entrance_margin"));
        _tipNonBuildableMeasured = MeasureText(I18n.Get("grown_child.territory.zones.non_buildable_tip"));

        _isCompactLayout = vh <= 540;
        int wideBarW = Math.Max(1, vw - (_isCompactLayout ? 16 : 32));

        float titleW = Game1.smallFont.MeasureString(_topBarTitle).X;
        float controlsW = _isCompactLayout ? 0f : Game1.smallFont.MeasureString(_topBarControls).X;
        int topPad = _isCompactLayout ? 14 : TopBarTextPadding;
        int textW = (int)Math.Ceiling(Math.Max(titleW, controlsW)) + topPad * 2;
        int topW = Math.Clamp(Math.Max(Math.Min(920, maxBarW), textW), Math.Min(180, wideBarW), wideBarW);
        int topH = _isCompactLayout
            ? Math.Clamp(Game1.smallFont.LineSpacing + 10, 34, 44)
            : Math.Max(78, Game1.smallFont.LineSpacing * 2 + 26);
        int topY = _isCompactLayout ? 4 : Math.Max(SafeMargin, 10);
        _topBarRect = new Rectangle((vw - topW) / 2, topY, topW, topH);
        float topMaxTextW = Math.Max(120f, _topBarRect.Width - topPad * 2f);
        _topBarTitleFitted = FitTextForWidth(_topBarTitle, topMaxTextW);
        _topBarControlsFitted = _isCompactLayout
            ? new PreMeasuredText(string.Empty, Vector2.Zero)
            : FitTextForWidth(_topBarControls, topMaxTextW);

        // v9.2.0/v9.2.1 Colored Zone Palette Toolbar (Territory Bounds edit mode only)
        LayoutPaletteBar(vw, wideBarW);

        _legendRect = Rectangle.Empty;
        _legendRows = 0;

        int botW = Math.Min(1200, wideBarW);
        int btnH = _isCompactLayout ? 34 : 48;
        int pad = _isCompactLayout ? 6 : 12;
        int gap = _isCompactLayout ? 4 : 8;

        int zoomBtnW = _isCompactLayout ? 32 : 48;
        int zoomLblW = (int)Math.Ceiling(Game1.smallFont.MeasureString("115%").X) + (_isCompactLayout ? 8 : 16);
        int zoomGroupW = zoomBtnW + (_isCompactLayout ? 2 : 4) + zoomLblW + (_isCompactLayout ? 2 : 4) + zoomBtnW;
        int centerW = ButtonWidthFor(_lblCenter, _isCompactLayout);

        if (_isInspectOnlyMode)
        {
            _modeToggleBtn = Rectangle.Empty;
            _clearBtn = Rectangle.Empty;
            _confirmBtn = Rectangle.Empty;

            int closeW = ButtonWidthFor(_lblCancel, _isCompactLayout);
            bool inspectTwoRows = !_isCompactLayout && (pad * 2 + zoomGroupW + gap * 2 + centerW + gap + closeW > botW);
            int inspectAvail = inspectTwoRows ? Math.Max(1, botW - pad * 2) : Math.Max(1, botW - pad * 2 - zoomGroupW - gap * 2);
            if (centerW + gap + closeW > inspectAvail)
            {
                int half = Math.Max(40, (inspectAvail - gap) / 2);
                centerW = half;
                closeW = Math.Max(40, inspectAvail - gap - half);
            }
            LayoutBottomBar(vw, vh, botW, btnH, gap, inspectTwoRows, out int rowTopY, out int rowBottomY);
            PlaceZoomGroup(pad, rowTopY, zoomBtnW, zoomLblW, btnH);
            _cancelBtn = new Rectangle(_bottomBarRect.Right - pad - closeW, rowBottomY, closeW, btnH);
            _centerBtn = new Rectangle(_cancelBtn.X - gap - centerW, rowBottomY, centerW, btnH);
            PreMeasureBottomButtons();
            PopulateGamepadClickableComponents();
            return;
        }

        string modeLongest = MeasureLonger(_lblModeSelect, _lblModePan);
        int modeW = ButtonWidthFor(modeLongest, _isCompactLayout);
        int confirmW = ButtonWidthFor(_lblConfirm, _isCompactLayout);
        int cancelW = ButtonWidthFor(_lblCancel, _isCompactLayout);
        int clearW = ButtonWidthFor(_lblClear, _isCompactLayout);

        bool twoRows;
        if (_isCompactLayout)
        {
            // v9.2.1 Compact Android / low-height mode: keep BottomBar strictly 1 row (<= 44px) so >50% map height stays open
            twoRows = false;
            int totalButtons = modeW + centerW + clearW + cancelW + confirmW;
            int availForButtons = Math.Max(1, botW - pad * 2 - zoomGroupW - gap * 5);
            if (totalButtons > availForButtons)
            {
                float scale = availForButtons / (float)totalButtons;
                modeW = Math.Max(40, (int)(modeW * scale));
                centerW = Math.Max(40, (int)(centerW * scale));
                clearW = Math.Max(40, (int)(clearW * scale));
                cancelW = Math.Max(40, (int)(cancelW * scale));
                confirmW = Math.Max(44, availForButtons - modeW - centerW - clearW - cancelW);
            }
        }
        else
        {
            int leftGroupW = zoomGroupW + gap + 4 + modeW;
            int totalRight = confirmW + cancelW + clearW + centerW + gap * 3;
            int oneRowRightAvail = botW - pad * 2 - leftGroupW - gap - 4;
            twoRows = totalRight > oneRowRightAvail;
            int rightAvail = twoRows ? Math.Max(1, botW - pad * 2) : oneRowRightAvail;

            if (totalRight > rightAvail)
            {
                float scale = rightAvail / (float)totalRight;
                confirmW = Math.Max(36, (int)(confirmW * scale));
                cancelW = Math.Max(36, (int)(cancelW * scale));
                clearW = Math.Max(36, (int)(clearW * scale));
                centerW = Math.Max(36, rightAvail - confirmW - cancelW - clearW - gap * 3);
            }
        }

        LayoutBottomBar(vw, vh, botW, btnH, gap, twoRows, out int topRowY, out int bottomRowY);
        PlaceZoomGroup(pad, topRowY, zoomBtnW, zoomLblW, btnH);
        _modeToggleBtn = new Rectangle(_zoomInBtn.Right + gap + (_isCompactLayout ? 0 : 4), topRowY, modeW, btnH);

        _confirmBtn = new Rectangle(_bottomBarRect.Right - pad - confirmW, bottomRowY, confirmW, btnH);
        _cancelBtn = new Rectangle(_confirmBtn.X - gap - cancelW, bottomRowY, cancelW, btnH);
        _clearBtn = new Rectangle(_cancelBtn.X - gap - clearW, bottomRowY, clearW, btnH);
        _centerBtn = new Rectangle(_clearBtn.X - gap - centerW, bottomRowY, centerW, btnH);

        PreMeasureBottomButtons();
        LayoutLegend(vw, vh);
        RebuildCounterTexts();
        PopulateGamepadClickableComponents();
    }

    private void LayoutPaletteBar(int vw, int wideBarW)
    {
        if (!_isTerritoryBoundsMode)
        {
            _paletteBarRect = Rectangle.Empty;
            _btnPaletteCrops = Rectangle.Empty;
            _btnPaletteRanch = Rectangle.Empty;
            _btnPaletteBuildings = Rectangle.Empty;
            _btnPaletteArtisan = Rectangle.Empty;
            _btnPaletteErase = Rectangle.Empty;
            _btnPaletteClearAll = Rectangle.Empty;
            return;
        }

        int pad = _isCompactLayout ? 6 : 10;
        int gap = _isCompactLayout ? 4 : 6;
        int btnH = _isCompactLayout ? 30 : 42;
        int swatchExtra = _isCompactLayout ? 16 : 22;

        int wCrops = ButtonWidthFor(_lblZoneCrops, _isCompactLayout) + swatchExtra;
        int wRanch = ButtonWidthFor(_lblZoneRanch, _isCompactLayout) + swatchExtra;
        int wBuildings = ButtonWidthFor(_lblZoneBuildings, _isCompactLayout) + swatchExtra;
        int wArtisan = ButtonWidthFor(_lblZoneArtisan, _isCompactLayout) + swatchExtra;
        int wErase = ButtonWidthFor(_lblZoneErase, _isCompactLayout);
        int wClearAll = ButtonWidthFor(_lblZoneClearAll, _isCompactLayout);

        int oneRowInner = wCrops + wRanch + wBuildings + wArtisan + wErase + wClearAll + gap * 5;
        int maxPalW = Math.Min(1160, wideBarW);
        int innerMax = Math.Max(1, maxPalW - pad * 2);

        // v9.2.1 In compact mode (vh <= 540), force 1 crisp row (<= 38px tall) with proportional button fit
        bool twoRows = !_isCompactLayout && (oneRowInner > innerMax);

        int palW;
        int palH;
        int topGap = _isCompactLayout ? 4 : 6;
        int vPad = _isCompactLayout ? 4 : 7;

        if (!twoRows)
        {
            if (oneRowInner > innerMax)
            {
                int rawBtnSum = wCrops + wRanch + wBuildings + wArtisan + wErase + wClearAll;
                int availSum = Math.Max(1, innerMax - gap * 5);
                float s = availSum / (float)rawBtnSum;
                wCrops = Math.Max(40, (int)(wCrops * s));
                wRanch = Math.Max(40, (int)(wRanch * s));
                wBuildings = Math.Max(40, (int)(wBuildings * s));
                wArtisan = Math.Max(40, (int)(wArtisan * s));
                wErase = Math.Max(36, (int)(wErase * s));
                wClearAll = Math.Max(40, availSum - wCrops - wRanch - wBuildings - wArtisan - wErase);
                oneRowInner = wCrops + wRanch + wBuildings + wArtisan + wErase + wClearAll + gap * 5;
            }
            palW = Math.Min(maxPalW, oneRowInner + pad * 2);
            palH = btnH + vPad * 2;
            _paletteBarRect = new Rectangle((vw - palW) / 2, _topBarRect.Bottom + topGap, palW, palH);
            int y = _paletteBarRect.Y + vPad;
            int x = _paletteBarRect.X + pad;
            _btnPaletteCrops = new Rectangle(x, y, wCrops, btnH); x += wCrops + gap;
            _btnPaletteRanch = new Rectangle(x, y, wRanch, btnH); x += wRanch + gap;
            _btnPaletteBuildings = new Rectangle(x, y, wBuildings, btnH); x += wBuildings + gap;
            _btnPaletteArtisan = new Rectangle(x, y, wArtisan, btnH); x += wArtisan + gap;
            _btnPaletteErase = new Rectangle(x, y, wErase, btnH); x += wErase + gap;
            _btnPaletteClearAll = new Rectangle(x, y, wClearAll, btnH);
        }
        else
        {
            int row1W = wCrops + wRanch + wBuildings + wArtisan + gap * 3;
            int row2W = wErase + wClearAll + gap;
            if (row1W > innerMax)
            {
                float s = innerMax / (float)row1W;
                wCrops = Math.Max(48, (int)(wCrops * s));
                wRanch = Math.Max(48, (int)(wRanch * s));
                wBuildings = Math.Max(48, (int)(wBuildings * s));
                wArtisan = Math.Max(48, innerMax - wCrops - wRanch - wBuildings - gap * 3);
                row1W = wCrops + wRanch + wBuildings + wArtisan + gap * 3;
            }
            if (row2W > innerMax)
            {
                int half = Math.Max(48, (innerMax - gap) / 2);
                wErase = half;
                wClearAll = innerMax - gap - half;
                row2W = wErase + wClearAll + gap;
            }
            palW = Math.Min(maxPalW, Math.Max(row1W, row2W) + pad * 2);
            palH = btnH * 2 + gap + vPad * 2;
            _paletteBarRect = new Rectangle((vw - palW) / 2, _topBarRect.Bottom + topGap, palW, palH);
            int y1 = _paletteBarRect.Y + vPad;
            int y2 = y1 + btnH + gap;
            int x1 = _paletteBarRect.X + (palW - row1W) / 2;
            _btnPaletteCrops = new Rectangle(x1, y1, wCrops, btnH); x1 += wCrops + gap;
            _btnPaletteRanch = new Rectangle(x1, y1, wRanch, btnH); x1 += wRanch + gap;
            _btnPaletteBuildings = new Rectangle(x1, y1, wBuildings, btnH); x1 += wBuildings + gap;
            _btnPaletteArtisan = new Rectangle(x1, y1, wArtisan, btnH);

            int x2 = _paletteBarRect.X + (palW - row2W) / 2;
            _btnPaletteErase = new Rectangle(x2, y2, wErase, btnH); x2 += wErase + gap;
            _btnPaletteClearAll = new Rectangle(x2, y2, wClearAll, btnH);
        }

        int swReserve = _isCompactLayout ? 24 : 38;
        int txtPad = _isCompactLayout ? 10 : 18;
        _btnPaletteCropsMeasured = FitTextForWidth(_lblZoneCrops, Math.Max(16f, _btnPaletteCrops.Width - swReserve));
        _btnPaletteRanchMeasured = FitTextForWidth(_lblZoneRanch, Math.Max(16f, _btnPaletteRanch.Width - swReserve));
        _btnPaletteBuildingsMeasured = FitTextForWidth(_lblZoneBuildings, Math.Max(16f, _btnPaletteBuildings.Width - swReserve));
        _btnPaletteArtisanMeasured = FitTextForWidth(_lblZoneArtisan, Math.Max(16f, _btnPaletteArtisan.Width - swReserve));
        _btnPaletteEraseMeasured = FitTextForWidth(_lblZoneErase, Math.Max(16f, _btnPaletteErase.Width - txtPad));
        _btnPaletteClearAllMeasured = FitTextForWidth(_lblZoneClearAll, Math.Max(16f, _btnPaletteClearAll.Width - txtPad));
    }

    private void PreMeasureBottomButtons()
    {
        int txtPad = _isCompactLayout ? 10 : 18;
        _btnZoomOutMeasured = FitTextForWidth("-", Math.Max(12f, _zoomOutBtn.Width - 8f));
        _btnZoomInMeasured = FitTextForWidth("+", Math.Max(12f, _zoomInBtn.Width - 8f));
        _btnCenterMeasured = FitTextForWidth(_lblCenter, Math.Max(16f, _centerBtn.Width - txtPad));
        _btnCancelMeasured = FitTextForWidth(_lblCancel, Math.Max(16f, _cancelBtn.Width - txtPad));
        if (!_isInspectOnlyMode)
        {
            _btnModePanMeasured = FitTextForWidth(_lblModePan, Math.Max(16f, _modeToggleBtn.Width - txtPad));
            _btnModeSelectMeasured = FitTextForWidth(_lblModeSelect, Math.Max(16f, _modeToggleBtn.Width - txtPad));
            _btnClearMeasured = FitTextForWidth(_lblClear, Math.Max(16f, _clearBtn.Width - txtPad));
            _btnConfirmMeasured = FitTextForWidth(_lblConfirm, Math.Max(16f, _confirmBtn.Width - txtPad));
        }
    }

    private void LayoutLegend(int vw, int vh)
    {
        _legendRows = _isTerritoryBoundsMode ? 3 : 2;
        _legendLabels[0] = I18n.Get("grown_child.farm_zone.legend.free");
        _legendLabels[1] = _isTerritoryBoundsMode ? I18n.Get("grown_child.farm_zone.legend.clear") : I18n.Get("grown_child.farm_zone.legend.blocked");
        _legendLabels[2] = _isTerritoryBoundsMode ? I18n.Get("grown_child.farm_zone.legend.blocked") : string.Empty;

        // Hide legend on tight low-height Android viewports (vh < 490) to maximize playable map area
        if (vh < 490)
        {
            _legendRect = Rectangle.Empty;
            return;
        }

        float maxTextW = 0f;
        for (int i = 0; i < _legendRows; i++)
            maxTextW = Math.Max(maxTextW, Game1.smallFont.MeasureString(_legendLabels[i]).X * LegendTextScale);

        int legendW = Math.Min(Math.Max(1, vw - 16), (int)Math.Ceiling(maxTextW) + LegendSwatch + 34);
        int legendH = _legendRows * LegendRowH + 12;
        int legendX = Math.Max(8, _bottomBarRect.X);
        int legendY = _bottomBarRect.Y - legendH - 8;
        int minPillReserve = Game1.smallFont.LineSpacing * 2 + 28;
        _legendRect = legendY >= TopContentBottom + 8 + minPillReserve
            ? new Rectangle(legendX, legendY, legendW, legendH)
            : Rectangle.Empty;
    }

    private void LayoutBottomBar(int vw, int vh, int botW, int btnH, int gap, bool twoRows, out int firstRowY, out int secondRowY)
    {
        int botH = _isCompactLayout
            ? (btnH + 8)
            : (twoRows ? btnH * 2 + gap + 20 : 68);
        int bottomMargin = _isCompactLayout ? 4 : 12;
        int botY = Math.Clamp(vh - botH - bottomMargin, Math.Min(TopContentBottom + 4, Math.Max(0, vh - botH)), Math.Max(0, vh - botH));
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
        int zGap = _isCompactLayout ? 2 : 4;
        _zoomOutBtn = new Rectangle(_bottomBarRect.X + pad, rowY, zoomBtnW, btnH);
        _zoomLabelRect = new Rectangle(_zoomOutBtn.Right + zGap, rowY, zoomLblW, btnH);
        _zoomInBtn = new Rectangle(_zoomLabelRect.Right + zGap, rowY, zoomBtnW, btnH);
    }

    private static int ButtonWidthFor(string label, bool compact = false)
    {
        int extra = compact ? 16 : 30;
        return Math.Max(compact ? 38 : 48, (int)Math.Ceiling(Game1.smallFont.MeasureString(label ?? string.Empty).X) + extra);
    }

    /// <summary>
    /// v9.2.1 + v9.3.1 (P1-5): Populates <see cref="IClickableMenu.allClickableComponents"/> with every visible palette
    /// and bottom-bar button linked for clean Gamepad D-Pad snapping (including 2-row palette split and Snappy overrides).
    /// </summary>
    public override void populateClickableComponentList()
    {
        PopulateGamepadClickableComponents();
    }

    public override void snapToDefaultClickableComponent()
    {
        if (allClickableComponents == null || allClickableComponents.Count == 0)
            PopulateGamepadClickableComponents();
        currentlySnappedComponent = getComponentWithID(100)
            ?? getComponentWithID(213)
            ?? getComponentWithID(210)
            ?? (allClickableComponents != null && allClickableComponents.Count > 0 ? allClickableComponents[0] : null);
        if (currentlySnappedComponent != null)
            snapCursorToCurrentSnappedComponent();
    }

    private void PopulateGamepadClickableComponents()
    {
        int prevSnapId = currentlySnappedComponent?.myID ?? -1;
        allClickableComponents ??= new List<ClickableComponent>(16);
        allClickableComponents.Clear();

        var paletteRow1 = new List<ClickableComponent>(6);
        var paletteRow2 = new List<ClickableComponent>(2);
        var bottomRow1 = new List<ClickableComponent>(7);
        var bottomRow2 = new List<ClickableComponent>(4);

        ClickableComponent? AddComp(Rectangle bounds, int id, string name, List<ClickableComponent> row)
        {
            if (bounds == Rectangle.Empty || bounds.Width <= 0 || bounds.Height <= 0)
                return null;
            var cc = new ClickableComponent(bounds, name)
            {
                myID = id,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                rightNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC
            };
            row.Add(cc);
            allClickableComponents.Add(cc);
            return cc;
        }

        if (_isTerritoryBoundsMode && _paletteBarRect != Rectangle.Empty)
        {
            bool paletteIsTwoRows = _btnPaletteErase != Rectangle.Empty
                && _btnPaletteCrops != Rectangle.Empty
                && _btnPaletteErase.Y > _btnPaletteCrops.Y + 4;
            var paletteToolsRow = paletteIsTwoRows ? paletteRow2 : paletteRow1;
            AddComp(_btnPaletteCrops, 100, "palette_crops", paletteRow1);
            AddComp(_btnPaletteRanch, 101, "palette_ranch", paletteRow1);
            AddComp(_btnPaletteBuildings, 102, "palette_buildings", paletteRow1);
            AddComp(_btnPaletteArtisan, 103, "palette_artisan", paletteRow1);
            AddComp(_btnPaletteErase, 104, "palette_erase", paletteToolsRow);
            AddComp(_btnPaletteClearAll, 105, "palette_clear_all", paletteToolsRow);
        }

        AddComp(_zoomOutBtn, 200, "zoom_out", bottomRow1);
        AddComp(_zoomInBtn, 201, "zoom_in", bottomRow1);
        if (!_isInspectOnlyMode)
            AddComp(_modeToggleBtn, 202, "mode_toggle", bottomRow1);

        bool bottomIsTwoRows = _centerBtn != Rectangle.Empty && _centerBtn.Y > _zoomOutBtn.Y + 4;
        var actionTargetRow = bottomIsTwoRows ? bottomRow2 : bottomRow1;
        AddComp(_centerBtn, 210, "center_home", actionTargetRow);
        if (!_isInspectOnlyMode)
            AddComp(_clearBtn, 211, "clear_auto", actionTargetRow);
        AddComp(_cancelBtn, 212, "cancel", actionTargetRow);
        if (!_isInspectOnlyMode)
            AddComp(_confirmBtn, 213, "confirm", actionTargetRow);

        static void LinkHorizontal(List<ClickableComponent> row)
        {
            for (int i = 0; i < row.Count; i++)
            {
                if (i > 0) row[i].leftNeighborID = row[i - 1].myID;
                if (i + 1 < row.Count) row[i].rightNeighborID = row[i + 1].myID;
            }
        }

        static void LinkVertical(List<ClickableComponent> upper, List<ClickableComponent> lower)
        {
            if (upper.Count == 0 || lower.Count == 0)
                return;
            for (int i = 0; i < upper.Count; i++)
                upper[i].downNeighborID = lower[Math.Min(i, lower.Count - 1)].myID;
            for (int i = 0; i < lower.Count; i++)
                lower[i].upNeighborID = upper[Math.Min(i, upper.Count - 1)].myID;
        }

        LinkHorizontal(paletteRow1);
        LinkHorizontal(paletteRow2);
        LinkHorizontal(bottomRow1);
        LinkHorizontal(bottomRow2);

        if (paletteRow2.Count > 0)
        {
            LinkVertical(paletteRow1, paletteRow2);
            LinkVertical(paletteRow2, bottomRow1);
        }
        else
        {
            LinkVertical(paletteRow1, bottomRow1);
        }
        LinkVertical(bottomRow1, bottomRow2);

        if (prevSnapId >= 0)
            currentlySnappedComponent = getComponentWithID(prevSnapId);
    }

    private static string MeasureLonger(string a, string b)
    {
        return Game1.smallFont.MeasureString(a).X >= Game1.smallFont.MeasureString(b).X ? a : b;
    }

    private bool IsInsideUiBars(int uiX, int uiY)
    {
        return _topBarRect.Contains(uiX, uiY)
            || (_paletteBarRect != Rectangle.Empty && _paletteBarRect.Contains(uiX, uiY))
            || _bottomBarRect.Contains(uiX, uiY)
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

    private void ShowTransientNotice(string text, bool isError = true)
    {
        _transientNoticeText = text ?? string.Empty;
        _transientNoticeIsError = isError;
        _transientNoticeUntilTick = ModEntry.CurrentTick + TransientNoticeDurationTicks;
        RebuildCounterTexts();
    }

    private bool IsTileInsideEntranceMarginRects(int tx, int ty)
    {
        for (int i = 0; i < _entranceMarginRects.Count; i++)
        {
            if (_entranceMarginRects[i].Contains(tx, ty))
                return true;
        }
        return false;
    }

    private void RebuildColoredZonesSummary()
    {
        _coloredZonesValidTiles = 0;
        _coloredZonesOverlapSibling = null;
        _coloredZonesHaveWarp = false;

        if (_coloredZones.Count == 0)
        {
            RebuildCounterTexts();
            return;
        }

        // v9.2.1 Zone-by-zone anti-overlap check (never compare the giant bounding box against siblings)
        for (int i = 0; i < _coloredZones.Count; i++)
        {
            if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                _targetLoc.NameOrUniqueName,
                _coloredZones[i].ToRectangle(),
                _profile.ChildNpcId,
                out string? conflict))
            {
                _coloredZonesOverlapSibling = conflict;
                break;
            }
        }

        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;

        var counted = new HashSet<Point>();
        for (int i = 0; i < _coloredZones.Count; i++)
        {
            Rectangle zr = _coloredZones[i].ToRectangle();
            int minX = Math.Clamp(zr.X, 0, mapW - 1);
            int minY = Math.Clamp(zr.Y, 0, mapH - 1);
            int maxX = Math.Clamp(zr.Right - 1, minX, mapW - 1);
            int maxY = Math.Clamp(zr.Bottom - 1, minY, mapH - 1);
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    Point pt = new(x, y);
                    if (!counted.Add(pt))
                        continue;
                    if (!_coloredZonesHaveWarp && GrownChildTerritoryHelper.IsWarpOrDoorTile(_targetLoc, x, y))
                        _coloredZonesHaveWarp = true;
                    if (!IsTileInsideAnySiblingTerritory(pt)
                        && !IsTileInsideEntranceMarginRects(x, y)
                        && !GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(_targetLoc, _profile, x, y)
                        && GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(_targetLoc, x, y))
                    {
                        _coloredZonesValidTiles++;
                    }
                }
            }
        }

        RebuildCounterTexts();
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
                bool inEntranceMargin = IsTileInsideEntranceMarginRects(x, y)
                    || GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(_targetLoc, _profile, x, y);
                bool tileOk;
                bool needsClearing = false;
                if (_isTerritoryBoundsMode)
                {
                    tileOk = !hitsSibling && !inEntranceMargin && GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(_targetLoc, x, y);
                    if (!_hasWarpTilesInSelection && GrownChildTerritoryHelper.IsWarpOrDoorTile(_targetLoc, x, y))
                        _hasWarpTilesInSelection = true;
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
                        && !inEntranceMargin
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

    private static bool IsNaturalClumpId(int id) => id is 600 or 602 or 672;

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

    private void RebuildCounterTexts()
    {
        if (_isInspectOnlyMode)
        {
            _pillVisible = false;
            return;
        }

        string countText;
        string subText;
        bool isError;
        bool hasTransient = !string.IsNullOrEmpty(_transientNoticeText) && ModEntry.CurrentTick < _transientNoticeUntilTick;

        if (_selectedRect != Rectangle.Empty)
        {
            countText = _isTerritoryBoundsMode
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

            bool hasOverlap = !string.IsNullOrEmpty(_overlapSiblingName);
            bool tooSmall = _validTileCount < MinValidTiles;
            bool warpBlocked = _isTerritoryBoundsMode && _hasWarpTilesInSelection;
            subText = hasOverlap
                ? I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = _overlapSiblingName! })
                : (tooSmall
                    ? I18n.Get("grown_child.farm_zone.need_min_tiles")
                    : (warpBlocked
                        ? I18n.Get("grown_child.territory.warp_blocked")
                        : (_hasOutsideTerritoryTiles
                            ? I18n.Get("grown_child.territory.outside_bounds_warn")
                            : (hasTransient ? _transientNoticeText : string.Empty))));
            isError = hasOverlap || tooSmall || warpBlocked || (hasTransient && _transientNoticeIsError);
            _pillVisible = true;
        }
        else if (_isTerritoryBoundsMode && _coloredZones.Count > 0)
        {
            countText = I18n.Get("grown_child.territory.zones.summary", new
            {
                count = _coloredZones.Count.ToString(),
                valid = _coloredZonesValidTiles.ToString()
            });
            bool hasOverlap = !string.IsNullOrEmpty(_coloredZonesOverlapSibling);
            bool tooSmall = _coloredZonesValidTiles < MinValidTiles;
            bool warpBlocked = _coloredZonesHaveWarp;
            subText = hasTransient
                ? _transientNoticeText
                : (hasOverlap
                    ? I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = _coloredZonesOverlapSibling! })
                    : (tooSmall
                        ? I18n.Get("grown_child.farm_zone.need_min_tiles")
                        : (warpBlocked ? I18n.Get("grown_child.territory.warp_blocked") : string.Empty)));
            isError = hasOverlap || tooSmall || warpBlocked || (hasTransient && _transientNoticeIsError);
            _pillVisible = true;
        }
        else if (hasTransient)
        {
            countText = _transientNoticeText;
            subText = string.Empty;
            isError = _transientNoticeIsError;
            _pillVisible = true;
        }
        else
        {
            _pillVisible = false;
            return;
        }

        int lineH = Game1.smallFont.LineSpacing;
        int maxPillW = Math.Max(120, Game1.uiViewport.Width - 32);
        _pillHasWarning = !string.IsNullOrEmpty(subText);
        _pillIsError = isError;

        _pillCountFitted = FitTextForWidth(countText, maxPillW - 32);
        _pillSubFitted = _pillHasWarning ? FitTextForWidth(subText, maxPillW - 32) : new PreMeasuredText(string.Empty, Vector2.Zero);

        float maxTextW = Math.Max(_pillCountFitted.Size.X, _pillSubFitted.Size.X);
        _pillW = Math.Min(maxPillW, (int)Math.Ceiling(maxTextW) + 32);
        _pillH = _pillHasWarning ? lineH * 2 + 18 : lineH + 14;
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

    private void CommitActiveDragToColoredZoneIfValid()
    {
        if (!_isTerritoryBoundsMode || _activeBrush == BrushErase || _selectedRect == Rectangle.Empty)
            return;

        FlushPendingSelectionEvaluation();
        if (_validTileCount < MinValidTiles || !string.IsNullOrEmpty(_overlapSiblingName) || _hasWarpTilesInSelection)
        {
            string rejectNotice = !string.IsNullOrEmpty(_overlapSiblingName)
                ? I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = _overlapSiblingName! })
                : (_hasWarpTilesInSelection
                    ? I18n.Get("grown_child.territory.warp_blocked")
                    : I18n.Get("grown_child.farm_zone.need_min_tiles"));

            Game1.playSound("cancel");
            // v9.2.1 Never leave a stuck red rectangle blocking the counter when colored zones already exist (or on 1x1 taps)
            if (_coloredZones.Count > 0 || (_selectedRect.Width <= 1 && _selectedRect.Height <= 1))
            {
                _selectedRect = Rectangle.Empty;
                _evaluatedTiles.Clear();
                _validTileCount = 0;
                _clearTileCount = 0;
                _overlapSiblingName = null;
                _hasWarpTilesInSelection = false;
                RebuildColoredZonesSummary();
            }
            ShowTransientNotice(rejectNotice, isError: true);
            return;
        }

        if (_coloredZones.Count >= ChildTerritoryData.MaxColoredZones)
        {
            Game1.playSound("cancel");
            _selectedRect = Rectangle.Empty;
            _evaluatedTiles.Clear();
            _validTileCount = 0;
            _clearTileCount = 0;
            RebuildColoredZonesSummary();
            ShowTransientNotice(I18n.Get("grown_child.territory.zones.max_reached"), isError: true);
            return;
        }

        _coloredZones.Add(new TerritoryColoredZone
        {
            Kind = TerritoryColoredZone.NormalizeKind(_activeBrush),
            X = _selectedRect.X,
            Y = _selectedRect.Y,
            Width = _selectedRect.Width,
            Height = _selectedRect.Height
        });
        _selectedRect = Rectangle.Empty;
        _evaluatedTiles.Clear();
        _validTileCount = 0;
        _clearTileCount = 0;
        _transientNoticeText = string.Empty;
        RebuildColoredZonesSummary();
        Game1.playSound("coin");
    }

    private void ClearLocalColoredZones()
    {
        if (_coloredZones.Count > 0 || _selectedRect != Rectangle.Empty)
        {
            _coloredZones.Clear();
            _selectedRect = Rectangle.Empty;
            _evaluatedTiles.Clear();
            _validTileCount = 0;
            _clearTileCount = 0;
            _overlapSiblingName = null;
            _hasWarpTilesInSelection = false;
            RebuildColoredZonesSummary();
            Game1.playSound("trashcan");
        }
        else
        {
            Game1.playSound("cancel");
        }
    }

    private bool RemoveColoredZoneAtTile(Point tile)
    {
        for (int i = _coloredZones.Count - 1; i >= 0; i--)
        {
            if (_coloredZones[i].ToRectangle().Contains(tile))
            {
                _coloredZones.RemoveAt(i);
                RebuildColoredZonesSummary();
                Game1.playSound("trashcan");
                return true;
            }
        }
        return false;
    }

    private void CycleBrush(int direction)
    {
        if (!_isTerritoryBoundsMode)
            return;

        var order = new List<string>(5) { TerritoryColoredZone.KindCrops };
        if (_targetIsBuildable)
        {
            order.Add(TerritoryColoredZone.KindRanch);
            order.Add(TerritoryColoredZone.KindBuildings);
        }
        order.Add(TerritoryColoredZone.KindArtisan);
        order.Add(BrushErase);

        int idx = order.IndexOf(_activeBrush);
        if (idx < 0) idx = 0;
        int next = (idx + direction + order.Count) % order.Count;
        _activeBrush = order[next];
        _isPanMode = false;
        Game1.playSound("shwip");
    }

    private bool CanConfirmSelection()
    {
        if (_isTerritoryBoundsMode && _coloredZones.Count > 0)
            return _coloredZonesValidTiles >= MinValidTiles && string.IsNullOrEmpty(_coloredZonesOverlapSibling) && !_coloredZonesHaveWarp;

        return _validTileCount >= MinValidTiles
            && _selectedRect != Rectangle.Empty
            && string.IsNullOrEmpty(_overlapSiblingName)
            && (!_isTerritoryBoundsMode || !_hasWarpTilesInSelection);
    }

    public void EnsureCameraRestored()
    {
        _isDraggingSelection = false;
        _isGamepadDraggingSelection = false;
        _isDraggingPan = false;
        _rightClickTracking = false;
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
            if (CanConfirmSelection())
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
            case Buttons.LeftThumbstickUp:
            case Buttons.LeftThumbstickDown:
            case Buttons.LeftThumbstickLeft:
            case Buttons.LeftThumbstickRight:
                // v9.3.1 (P1-5): Left stick exclusively pans the aerial camera; never snap cursor onto UI bars.
                return;
            case Buttons.DPadUp:
            case Buttons.DPadDown:
            case Buttons.DPadLeft:
            case Buttons.DPadRight:
                if (Game1.options.SnappyMenus && !_isDraggingSelection)
                {
                    if (currentlySnappedComponent == null)
                    {
                        snapToDefaultClickableComponent();
                        return;
                    }
                    base.receiveGamePadButton(b);
                    return;
                }
                return;
            case Buttons.B:
                // v9.3.1 (P1-5): Cancel an active gamepad drag first; require a second B press to close the menu.
                if (_isDraggingSelection || _isGamepadDraggingSelection)
                {
                    _isDraggingSelection = false;
                    _isGamepadDraggingSelection = false;
                    _selectedRect = Rectangle.Empty;
                    _evaluatedTiles.Clear();
                    _validTileCount = 0;
                    _clearTileCount = 0;
                    _overlapSiblingName = null;
                    _hasWarpTilesInSelection = false;
                    RebuildColoredZonesSummary();
                    Game1.playSound("cancel");
                    return;
                }
                CancelAndClose();
                return;
            case Buttons.LeftTrigger:
                AdjustZoom(-ZoomStep);
                return;
            case Buttons.RightTrigger:
                AdjustZoom(ZoomStep);
                return;
            case Buttons.LeftShoulder:
                if (_isTerritoryBoundsMode)
                {
                    CycleBrush(-1);
                    return;
                }
                break;
            case Buttons.RightShoulder:
                if (_isTerritoryBoundsMode)
                {
                    CycleBrush(+1);
                    return;
                }
                break;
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
            case Buttons.RightStick:
                CenterCameraOnHome();
                return;
            case Buttons.Back:
                if (_isTerritoryBoundsMode)
                {
                    ClearLocalColoredZones();
                    return;
                }
                break;
            case Buttons.X:
                if (_isInspectOnlyMode)
                    return;
                // v9.2.1 Protect against accidental territory wipe: first clear local painted zones without closing;
                // require an intentional double-press to reset the saved territory to Auto and close.
                if (_isTerritoryBoundsMode && (_coloredZones.Count > 0 || _selectedRect != Rectangle.Empty))
                {
                    ClearLocalColoredZones();
                    return;
                }
                if (ModEntry.CurrentTick < _gamepadClearArmedUntilTick)
                {
                    _gamepadClearArmedUntilTick = 0UL;
                    ClearToAutoAndClose();
                }
                else
                {
                    _gamepadClearArmedUntilTick = ModEntry.CurrentTick + GamepadClearArmTicks;
                    Game1.playSound("dwop");
                    ShowTransientNotice(_lblClear, isError: false);
                }
                return;
            case Buttons.Start:
                if (_isInspectOnlyMode)
                    return;
                FlushPendingSelectionEvaluation();
                if (CanConfirmSelection())
                    ConfirmAndClose();
                else
                    Game1.playSound("cancel");
                return;
            case Buttons.A:
                // v9.2.1 Never start a hidden map drag behind UI bars: click the hovered UI button instead!
                int uiX = Game1.getMouseX(ui_scale: true);
                int uiY = Game1.getMouseY(ui_scale: true);
                if (!_isDraggingSelection && IsInsideUiBars(uiX, uiY))
                {
                    receiveLeftClick(uiX, uiY, playSound: true);
                    return;
                }
                if (!_isInspectOnlyMode && !_isPanMode)
                {
                    Point cur = GetWorldTileAtCurrentMouse();
                    if (_isTerritoryBoundsMode && _activeBrush == BrushErase)
                    {
                        if (!RemoveColoredZoneAtTile(cur))
                            Game1.playSound("cancel");
                        return;
                    }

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
                        if (_isTerritoryBoundsMode)
                            CommitActiveDragToColoredZoneIfValid();
                        else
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

        // v9.2.0 Colored Zone Palette Toolbar clicks
        if (_isTerritoryBoundsMode && _paletteBarRect != Rectangle.Empty && _paletteBarRect.Contains(x, y))
        {
            if (_btnPaletteCrops.Contains(x, y))
            {
                _activeBrush = TerritoryColoredZone.KindCrops;
                _isPanMode = false;
                Game1.playSound("smallSelect");
                return;
            }
            if (_btnPaletteRanch.Contains(x, y))
            {
                if (_targetIsBuildable)
                {
                    _activeBrush = TerritoryColoredZone.KindRanch;
                    _isPanMode = false;
                    Game1.playSound("smallSelect");
                }
                else
                {
                    Game1.playSound("cancel");
                    ShowTransientNotice(_tipNonBuildableMeasured.Text, isError: true);
                }
                return;
            }
            if (_btnPaletteBuildings.Contains(x, y))
            {
                if (_targetIsBuildable)
                {
                    _activeBrush = TerritoryColoredZone.KindBuildings;
                    _isPanMode = false;
                    Game1.playSound("smallSelect");
                }
                else
                {
                    Game1.playSound("cancel");
                    ShowTransientNotice(_tipNonBuildableMeasured.Text, isError: true);
                }
                return;
            }
            if (_btnPaletteArtisan.Contains(x, y))
            {
                _activeBrush = TerritoryColoredZone.KindArtisan;
                _isPanMode = false;
                Game1.playSound("smallSelect");
                return;
            }
            if (_btnPaletteErase.Contains(x, y))
            {
                _activeBrush = BrushErase;
                _isPanMode = false;
                Game1.playSound("smallSelect");
                return;
            }
            if (_btnPaletteClearAll.Contains(x, y))
            {
                ClearLocalColoredZones();
                return;
            }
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
            if (CanConfirmSelection())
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

        Point clickedTile = GetWorldTileAtCurrentMouse();
        if (_isTerritoryBoundsMode && _activeBrush == BrushErase)
        {
            if (!RemoveColoredZoneAtTile(clickedTile))
                Game1.playSound("cancel");
            return;
        }

        // Start rectangular selection drag
        _isDraggingSelection = true;
        _isGamepadDraggingSelection = false;
        _dragAnchorTile = clickedTile;
        _dragCurrentTile = clickedTile;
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
        bool wasSelecting = _isDraggingSelection && !_isGamepadDraggingSelection;
        _isDraggingSelection = false;
        _isGamepadDraggingSelection = false;
        _isDraggingPan = false;
        FlushPendingSelectionEvaluation();

        if (wasSelecting && _isTerritoryBoundsMode)
            CommitActiveDragToColoredZoneIfValid();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        // v9.2.1 Ignore right-click while an active left-drag selection is underway or inside UI bars
        if (_isDraggingSelection || IsInsideUiBars(x, y))
            return;

        MouseState ms = Game1.input.GetMouseState();
        int mx = Game1.getMouseX(ui_scale: false);
        int my = Game1.getMouseY(ui_scale: false);
        _isDraggingPan = true;
        _lastPanMousePx = new Point(mx, my);
        _rightClickTracking = _isTerritoryBoundsMode;
        _rightClickMoved = false;
        _rightClickStartRawPx = new Point(ms.X, ms.Y);
        _rightClickDownTile = GetWorldTileAtCurrentMouse();
    }

    public override void update(GameTime time)
    {
        base.update(time);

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
            bool leftStickPanning = Math.Abs(pad.ThumbSticks.Left.X) > 0.2f || Math.Abs(pad.ThumbSticks.Left.Y) > 0.2f;
            if (Math.Abs(pad.ThumbSticks.Left.X) > 0.2f)
                moveX += pad.ThumbSticks.Left.X;
            if (Math.Abs(pad.ThumbSticks.Left.Y) > 0.2f)
                moveY -= pad.ThumbSticks.Left.Y;

            // v9.3.2 (Fix 2): Starting to pan with Left Stick releases a D-Pad-snapped cursor from UI bars
            // back to the center of the open map so pressing A paints immediately (100% and 140% UI scale).
            if (leftStickPanning && currentlySnappedComponent != null)
            {
                int curUiX = Game1.getMouseX(ui_scale: true);
                int curUiY = Game1.getMouseY(ui_scale: true);
                if (IsInsideUiBars(curUiX, curUiY))
                {
                    currentlySnappedComponent = null;
                    int centerUiX = Math.Max(1, Game1.uiViewport.Width) / 2;
                    int mapTopY = TopContentBottom;
                    int mapBottomY = _bottomBarRect.Y > mapTopY ? _bottomBarRect.Y : Math.Max(mapTopY + 2, Game1.uiViewport.Height);
                    Game1.setMousePosition(centerUiX, (mapTopY + mapBottomY) / 2, ui_scale: true);
                }
            }

            // v9.3.1 (P1-5): When SnappyMenus is active and not dragging, D-Pad navigates UI buttons instead of panning.
            if (!Game1.options.SnappyMenus || _isDraggingSelection)
            {
                if (pad.DPad.Left == ButtonState.Pressed)
                    moveX = Math.Min(moveX, 0f) - 1f;
                if (pad.DPad.Right == ButtonState.Pressed)
                    moveX = Math.Max(moveX, 0f) + 1f;
                if (pad.DPad.Up == ButtonState.Pressed)
                    moveY = Math.Min(moveY, 0f) - 1f;
                if (pad.DPad.Down == ButtonState.Pressed)
                    moveY = Math.Max(moveY, 0f) + 1f;
            }
            moveX = Math.Clamp(moveX, -2f, 2f);
            moveY = Math.Clamp(moveY, -2f, 2f);
        }

        if (Math.Abs(moveX) > 0.01f || Math.Abs(moveY) > 0.01f)
            PanViewportPixels((int)Math.Round(moveX * panSpeed), (int)Math.Round(moveY * panSpeed));

        // Expire transient pill notice cleanly via ModEntry.CurrentTick (0 Game1.ticks)
        if (!string.IsNullOrEmpty(_transientNoticeText) && ModEntry.CurrentTick >= _transientNoticeUntilTick)
        {
            _transientNoticeText = string.Empty;
            RebuildCounterTexts();
        }

        // Right-mouse drag panning + quick right-click erase in Territory Bounds mode
        // v9.2.1 Measure 8px raw-screen threshold (independent of _currentZoom) and do NOT pan until exceeded!
        MouseState ms = Game1.input.GetMouseState();
        if (ms.RightButton == ButtonState.Pressed && _isDraggingPan)
        {
            int mx = Game1.getMouseX(ui_scale: false);
            int my = Game1.getMouseY(ui_scale: false);
            if (_rightClickTracking && !_rightClickMoved)
            {
                if (Math.Abs(ms.X - _rightClickStartRawPx.X) > 8 || Math.Abs(ms.Y - _rightClickStartRawPx.Y) > 8)
                {
                    _rightClickMoved = true;
                    _lastPanMousePx = new Point(mx, my);
                }
            }
            if (!_rightClickTracking || _rightClickMoved)
            {
                int dx = _lastPanMousePx.X - mx;
                int dy = _lastPanMousePx.Y - my;
                _lastPanMousePx = new Point(mx, my);
                PanViewportPixels(dx, dy);
            }
        }
        else if (_isDraggingPan && ms.RightButton == ButtonState.Released && (!_isPanMode || ms.LeftButton == ButtonState.Released))
        {
            _isDraggingPan = false;
            if (_rightClickTracking)
            {
                _rightClickTracking = false;
                if (!_rightClickMoved && _isTerritoryBoundsMode)
                    RemoveColoredZoneAtTile(_rightClickDownTile);
            }
        }

        if (_isDraggingSelection && !_isGamepadDraggingSelection && ms.LeftButton == ButtonState.Released)
        {
            _isDraggingSelection = false;
            FlushPendingSelectionEvaluation();
            if (_isTerritoryBoundsMode)
                CommitActiveDragToColoredZoneIfValid();
        }

        _hoverTile = GetWorldTileAtCurrentMouse();
        // v9.2.1 Cache hover validity ONLY when _hoverTile changes (0 obstacle/clump scans in draw() at 60 FPS)
        if (!_isInspectOnlyMode && _hoverTile != _cachedHoverTile)
        {
            _cachedHoverTile = _hoverTile;
            bool inMargin = IsTileInsideEntranceMarginRects(_hoverTile.X, _hoverTile.Y)
                || GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(_targetLoc, _profile, _hoverTile.X, _hoverTile.Y);
            _cachedHoverTileValid = _isTerritoryBoundsMode
                ? (!inMargin && !IsTileInsideAnySiblingTerritory(_hoverTile)
                    && GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(_targetLoc, _hoverTile.X, _hoverTile.Y))
                : (!inMargin && !IsTileInsideAnySiblingTerritory(_hoverTile)
                    && GrownChildTerritoryHelper.IsTileInsideTerritory(_profile, _hoverTile)
                    && GrownChildMiniFarmService.IsTileValidForMiniFarmZonePreview(_targetLoc, _hoverTile.ToVector2(), _profile.ChildNpcId));
        }

        if (_isDraggingSelection && _hoverTile != _dragCurrentTile)
        {
            _dragCurrentTile = _hoverTile;
            UpdateSelectionFromDrag(_dragAnchorTile, _dragCurrentTile);
        }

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

        bool useColoredZones = _isTerritoryBoundsMode && _coloredZones.Count > 0;
        Rectangle chosen;
        int validCount;
        List<TerritoryColoredZone>? commitZones = null;

        if (useColoredZones)
        {
            RebuildColoredZonesSummary();
            if (_coloredZonesValidTiles < MinValidTiles)
            {
                Game1.playSound("cancel");
                ShowTransientNotice(I18n.Get("grown_child.farm_zone.need_min_tiles"), isError: true);
                return;
            }
            if (_coloredZonesHaveWarp)
            {
                Game1.playSound("cancel");
                ShowTransientNotice(I18n.Get("grown_child.territory.warp_blocked"), isError: true);
                return;
            }
            chosen = GrownChildTerritoryHelper.ComputeBoundingRect(_coloredZones);
            if (chosen == Rectangle.Empty)
            {
                Game1.playSound("cancel");
                return;
            }
            // v9.2.1 Zone-by-zone anti-overlap check (matches Host ApplyTerritoryBoundsAssignment 1-to-1)
            string? conflictSibling = null;
            bool overlapsSibling = false;
            for (int i = 0; i < _coloredZones.Count; i++)
            {
                if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                    _targetLoc.NameOrUniqueName,
                    _coloredZones[i].ToRectangle(),
                    _profile.ChildNpcId,
                    out conflictSibling))
                {
                    overlapsSibling = true;
                    break;
                }
            }
            if (overlapsSibling)
            {
                _coloredZonesOverlapSibling = conflictSibling;
                Game1.playSound("cancel");
                ShowTransientNotice(
                    I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = conflictSibling ?? string.Empty }),
                    isError: true);
                return;
            }
            validCount = _coloredZonesValidTiles;
            commitZones = new List<TerritoryColoredZone>(_coloredZones.Count + _preservedHiddenZones.Count);
            for (int i = 0; i < _coloredZones.Count; i++)
                commitZones.Add(_coloredZones[i].Clone());
            // v9.3.10 (A3h): Ranch / Buildings zones hidden on a non-buildable map are kept as they were
            for (int i = 0; i < _preservedHiddenZones.Count && commitZones.Count < ChildTerritoryData.MaxColoredZones; i++)
                commitZones.Add(_preservedHiddenZones[i].Clone());
        }
        else
        {
            RebuildSelectionEvaluation();
            if (_selectedRect == Rectangle.Empty || _validTileCount < MinValidTiles)
            {
                Game1.playSound("cancel");
                ShowTransientNotice(I18n.Get("grown_child.farm_zone.need_min_tiles"), isError: true);
                return;
            }

            if (_isTerritoryBoundsMode && _hasWarpTilesInSelection)
            {
                Game1.playSound("cancel");
                ShowTransientNotice(I18n.Get("grown_child.territory.warp_blocked"), isError: true);
                return;
            }

            if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                    _targetLoc.NameOrUniqueName,
                    _selectedRect,
                    _profile.ChildNpcId,
                    out string? conflictSibling))
            {
                _overlapSiblingName = conflictSibling;
                Game1.playSound("cancel");
                ShowTransientNotice(
                    I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = conflictSibling ?? string.Empty }),
                    isError: true);
                return;
            }

            chosen = _selectedRect;
            validCount = _validTileCount;
            if (_isTerritoryBoundsMode)
                commitZones = new List<TerritoryColoredZone>();
        }

        _actionCommitted = true;
        Game1.playSound(_isTerritoryBoundsMode ? "shiny4" : "coin");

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
                targetLocationName: _isRelocatingTerritory ? _targetLoc.NameOrUniqueName : null,
                coloredZones: commitZones);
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
        int topSafeY = TopContentBottom + 6;
        int botSafeY = _bottomBarRect.Y - 12;

        // 0A. Sibling territories on the same map
        for (int i = 0; i < _siblingTerritories.Count; i++)
        {
            Rectangle sibRect = _siblingTerritories[i].Bounds;
            PreMeasuredText sibTxt = _siblingMeasured[i];
            DrawWorldRectOverlay(b, sibRect, new Color(236, 112, 54) * 0.30f, new Color(255, 138, 72) * 0.92f, borderPx: 3);
            Rectangle sibUi = WorldRectToUiRect(sibRect);
            int sx = sibUi.X + Math.Max(0, (sibUi.Width - (int)sibTxt.Size.X) / 2);
            int sy = Math.Clamp(sibUi.Y + 6, topSafeY, Math.Max(topSafeY, botSafeY - (int)sibTxt.Size.Y));
            DrawPillLabel(b, sibTxt, new Point(sx, sy), new Color(132, 46, 22) * 0.90f, Color.White);
        }

        // 0B. Own territory boundary frame (cyan) in mini-farm edit mode or inspect-only mode
        if ((_isInspectOnlyMode || !_isTerritoryBoundsMode) && _ownTerritoryRect != Rectangle.Empty)
        {
            DrawWorldRectOverlay(b, _ownTerritoryRect, new Color(84, 212, 224) * 0.12f, new Color(112, 232, 246) * 0.92f, borderPx: 3);
        }

        // 0C. v9.2.0 Painted colored zones (Territory Bounds edit mode AND Inspect-Only mode)
        if ((_isTerritoryBoundsMode || _isInspectOnlyMode) && _coloredZones.Count > 0)
        {
            for (int i = 0; i < _coloredZones.Count; i++)
            {
                var z = _coloredZones[i];
                Rectangle zRect = z.ToRectangle();
                GetZoneColors(z.Kind, out Color fill, out Color border, out Color badgeBg, out PreMeasuredText tag);
                DrawWorldRectOverlay(b, zRect, fill, border, borderPx: 3);
                Rectangle zUi = WorldRectToUiRect(zRect);
                int tx = zUi.X + 10;
                int ty = Math.Clamp(zUi.Y + 6, topSafeY, Math.Max(topSafeY, botSafeY - (int)tag.Size.Y));
                DrawPillLabel(b, tag, new Point(tx, ty), badgeBg, Color.White);
            }
        }

        // 0D. v9.2.1 Protected house-entrance & mailbox safety margin drawn ON TOP of colored zones so always visible
        for (int i = 0; i < _entranceMarginRects.Count; i++)
        {
            Rectangle mRect = _entranceMarginRects[i];
            DrawWorldRectOverlay(b, mRect, EntranceMarginFill, EntranceMarginBorder, borderPx: 2);
            if (i == 0 && (_isTerritoryBoundsMode || _isInspectOnlyMode))
            {
                Rectangle mUi = WorldRectToUiRect(mRect);
                int tx = mUi.X + Math.Max(0, (mUi.Width - (int)_tagEntranceMarginMeasured.Size.X) / 2);
                int ty = Math.Clamp(mUi.Bottom + 4, topSafeY, Math.Max(topSafeY, botSafeY - (int)_tagEntranceMarginMeasured.Size.Y));
                DrawPillLabel(b, _tagEntranceMarginMeasured, new Point(tx, ty), EntranceMarginBadgeBg, OverlayWarmText);
            }
        }

        // 0E. Inspect-only mode: soft green mini-farm zone + crisp pill markers over every owned estate building
        if (_isInspectOnlyMode)
        {
            if (_ownMiniFarmRect != Rectangle.Empty && _coloredZones.Count == 0)
            {
                DrawWorldRectOverlay(b, _ownMiniFarmRect, new Color(64, 208, 96) * 0.22f, new Color(138, 246, 158) * 0.92f, borderPx: 3);
            }

            for (int i = 0; i < _ownedBuildingLabels.Count; i++)
            {
                Rectangle bRect = _ownedBuildingLabels[i].Bounds;
                PreMeasuredText bTxt = _buildingMeasured[i];
                Rectangle bUi = WorldRectToUiRect(bRect);
                DrawRectBorder(b, bUi, new Color(255, 228, 118) * 0.90f, 2);
                int lx = bUi.X + (bUi.Width - (int)bTxt.Size.X) / 2;
                int ly = Math.Clamp(bUi.Y - (int)bTxt.Size.Y - 8, topSafeY, Math.Max(topSafeY, botSafeY - (int)bTxt.Size.Y));
                DrawPillLabel(b, bTxt, new Point(lx, ly), new Color(32, 64, 108) * 0.92f, Color.White);
            }
        }

        // 1. Existing custom zone/territory preview (blue/gold) if present and different from active selection
        if (!_isInspectOnlyMode && _coloredZones.Count == 0 && _existingRect != Rectangle.Empty && _existingRect != _selectedRect)
        {
            DrawWorldRectOverlay(b, _existingRect, new Color(64, 152, 232) * 0.28f, new Color(255, 214, 78) * 0.92f, borderPx: 3);
            Rectangle badgeRect = WorldRectToUiRect(_existingRect);
            int bx = badgeRect.X + Math.Max(0, (badgeRect.Width - (int)_existingBadgeMeasured.Size.X) / 2);
            int by = Math.Max(topSafeY, badgeRect.Y - (int)_existingBadgeMeasured.Size.Y - 8);
            DrawPillLabel(b, _existingBadgeMeasured, new Point(bx, by), new Color(34, 62, 108) * 0.90f, Color.White);
        }

        // 2. Live per-tile selection overlay (viewport-culled for 60 FPS on large 30x20+ rectangles)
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
            Color outerBorder = (_validTileCount >= MinValidTiles && string.IsNullOrEmpty(_overlapSiblingName) && (!_isTerritoryBoundsMode || !_hasWarpTilesInSelection))
                ? (_isTerritoryBoundsMode ? GetBrushSwatchColor(_activeBrush) : new Color(255, 234, 96))
                : new Color(255, 108, 92);
            DrawRectBorder(b, selUi, outerBorder, 3);
        }
        else if (!_isInspectOnlyMode && !IsInsideUiBars(mx, my) && !_isPanMode)
        {
            Rectangle hRect = WorldTileToUiRect(_hoverTile.X, _hoverTile.Y);
            if (_isTerritoryBoundsMode && _activeBrush == BrushErase)
            {
                b.Draw(Game1.staminaRect, hRect, new Color(230, 82, 74) * 0.35f);
                DrawRectBorder(b, hRect, new Color(255, 180, 170), 2);
            }
            else
            {
                Color hTint = _cachedHoverTileValid
                    ? (_isTerritoryBoundsMode ? GetBrushSwatchColor(_activeBrush) : new Color(92, 224, 118))
                    : new Color(230, 82, 74);
                b.Draw(Game1.staminaRect, hRect, hTint * 0.36f);
                DrawRectBorder(b, hRect, Color.White * 0.88f, 2);
            }
        }

        // 3. Top Header Bar + Colored Zone Palette Toolbar
        DrawTopHeaderBar(b);
        if (_isTerritoryBoundsMode && _paletteBarRect != Rectangle.Empty)
            DrawPaletteBar(b, mx, my);

        // 4. Bottom Control Bar
        DrawBottomControlBar(b, mx, my);

        // 5. Mini color legend
        if (!_isInspectOnlyMode && _legendRect != Rectangle.Empty)
            DrawLegend(b);

        // 6. Live Counter / Transient Notice Pill (positioned with hard 0-overlap against Legend)
        if (!_isInspectOnlyMode && _pillVisible)
            DrawSelectionCounterPill(b);

        // 7. Tooltip for disabled Ranch/Buildings brushes on non-buildable maps
        if (_isTerritoryBoundsMode && !_targetIsBuildable
            && (_btnPaletteRanch.Contains(mx, my) || _btnPaletteBuildings.Contains(mx, my)))
        {
            Rectangle anchorBtn = _btnPaletteRanch.Contains(mx, my) ? _btnPaletteRanch : _btnPaletteBuildings;
            int tipW = (int)Math.Ceiling(_tipNonBuildableMeasured.Size.X) + 20;
            int tipH = (int)Math.Ceiling(_tipNonBuildableMeasured.Size.Y) + 12;
            int tipX = Math.Clamp(anchorBtn.Center.X - tipW / 2, 12, Math.Max(12, Game1.uiViewport.Width - tipW - 12));
            int tipY = anchorBtn.Bottom + 8;
            Rectangle tipRect = new(tipX, tipY, tipW, tipH);
            b.Draw(Game1.staminaRect, tipRect, OverlayDarkBg);
            DrawRectBorder(b, tipRect, new Color(255, 196, 132), 2);
            GrownChildUiText.Draw(b, _tipNonBuildableMeasured.Text, Game1.smallFont, new Vector2(tipX + 10, tipY + 6), OverlayWarmText, 1.0f);
        }

        drawMouse(b);
    }

    private void GetZoneColors(string kind, out Color fill, out Color border, out Color badgeBg, out PreMeasuredText tag)
    {
        // v9.2.1 Direct switch on pre-normalized z.Kind (0 Trim/ToLowerInvariant string allocations per frame)
        switch (kind)
        {
            case TerritoryColoredZone.KindRanch:
                fill = ZoneRanchFill;
                border = ZoneRanchBorder;
                badgeBg = ZoneRanchBadgeBg;
                tag = _tagRanchMeasured;
                return;
            case TerritoryColoredZone.KindBuildings:
                fill = ZoneBuildingsFill;
                border = ZoneBuildingsBorder;
                badgeBg = ZoneBuildingsBadgeBg;
                tag = _tagBuildingsMeasured;
                return;
            case TerritoryColoredZone.KindArtisan:
                fill = ZoneArtisanFill;
                border = ZoneArtisanBorder;
                badgeBg = ZoneArtisanBadgeBg;
                tag = _tagArtisanMeasured;
                return;
            default:
                fill = ZoneCropsFill;
                border = ZoneCropsBorder;
                badgeBg = ZoneCropsBadgeBg;
                tag = _tagCropsMeasured;
                return;
        }
    }

    private static Color GetBrushSwatchColor(string brush)
    {
        return brush switch
        {
            TerritoryColoredZone.KindRanch => ZoneRanchSwatch,
            TerritoryColoredZone.KindBuildings => ZoneBuildingsSwatch,
            TerritoryColoredZone.KindArtisan => ZoneArtisanSwatch,
            _ => ZoneCropsSwatch
        };
    }

    private void DrawPaletteBar(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _paletteBarRect.X, _paletteBarRect.Y, _paletteBarRect.Width, _paletteBarRect.Height,
            new Color(246, 232, 202) * 0.96f, 1f, drawShadow: true);

        DrawPaletteBrushButton(b, _btnPaletteCrops, _btnPaletteCropsMeasured, ZoneCropsSwatch,
            selected: !_isPanMode && _activeBrush == TerritoryColoredZone.KindCrops, enabled: true, _isCompactLayout, mx, my);
        DrawPaletteBrushButton(b, _btnPaletteRanch, _btnPaletteRanchMeasured, ZoneRanchSwatch,
            selected: !_isPanMode && _activeBrush == TerritoryColoredZone.KindRanch, enabled: _targetIsBuildable, _isCompactLayout, mx, my);
        DrawPaletteBrushButton(b, _btnPaletteBuildings, _btnPaletteBuildingsMeasured, ZoneBuildingsSwatch,
            selected: !_isPanMode && _activeBrush == TerritoryColoredZone.KindBuildings, enabled: _targetIsBuildable, _isCompactLayout, mx, my);
        DrawPaletteBrushButton(b, _btnPaletteArtisan, _btnPaletteArtisanMeasured, ZoneArtisanSwatch,
            selected: !_isPanMode && _activeBrush == TerritoryColoredZone.KindArtisan, enabled: true, _isCompactLayout, mx, my);

        bool eraseSelected = !_isPanMode && _activeBrush == BrushErase;
        DrawNativeButton(b, _btnPaletteErase, _btnPaletteEraseMeasured,
            eraseSelected ? new Color(255, 198, 186) : new Color(238, 224, 198),
            enabled: true, bold: eraseSelected, mx, my);
        if (eraseSelected)
            DrawRectBorder(b, _btnPaletteErase, new Color(214, 62, 52), 2);

        bool canClearZones = _coloredZones.Count > 0 || _selectedRect != Rectangle.Empty;
        DrawNativeButton(b, _btnPaletteClearAll, _btnPaletteClearAllMeasured,
            canClearZones ? new Color(248, 224, 182) : new Color(214, 208, 198),
            enabled: canClearZones, bold: false, mx, my);
    }

    private static void DrawPaletteBrushButton(
        SpriteBatch b,
        Rectangle rect,
        PreMeasuredText measured,
        Color swatch,
        bool selected,
        bool enabled,
        bool compact,
        int mx,
        int my)
    {
        bool hovered = enabled && rect.Contains(mx, my);
        Color baseTint = !enabled
            ? new Color(196, 190, 182)
            : (selected ? Color.Lerp(swatch, Color.White, 0.55f) : new Color(240, 228, 202));
        Color boxTint = hovered ? Color.Lerp(baseTint, Color.White, 0.22f) : baseTint;

        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);
        if (selected && enabled)
            DrawRectBorder(b, rect, swatch, 2);

        int swSize = compact ? 10 : 14;
        int leftPad = compact ? 6 : 10;
        int swGap = compact ? 4 : 6;
        int rightPad = compact ? 4 : 8;
        Rectangle swRect = new(rect.X + leftPad, rect.Y + (rect.Height - swSize) / 2, swSize, swSize);
        b.Draw(Game1.staminaRect, swRect, enabled ? swatch : swatch * 0.40f);
        DrawRectBorder(b, swRect, enabled ? new Color(46, 32, 20) : new Color(110, 104, 98), 1);

        int textAreaX = swRect.Right + swGap;
        int textAreaW = Math.Max(10, rect.Right - rightPad - textAreaX);
        float px = (float)Math.Round(textAreaX + Math.Max(0f, (textAreaW - measured.Size.X) / 2f));
        float py = (float)Math.Round(rect.Y + (rect.Height - measured.Size.Y) / 2f + 1f);
        Color textCol = !enabled ? new Color(128, 120, 112) : (selected ? new Color(48, 24, 10) : Game1.textColor);
        GrownChildUiText.Draw(b, measured.Text, Game1.smallFont, new Vector2(px, py), textCol, 1.0f);
    }

    private void DrawLegend(SpriteBatch b)
    {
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
                ? I18n.Get("grown_child.territory.zones.controls")
                : I18n.Get("grown_child.farm_zone.controls"));
    }

    private void DrawTopHeaderBar(SpriteBatch b)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _topBarRect.X, _topBarRect.Y, _topBarRect.Width, _topBarRect.Height,
            new Color(250, 238, 210) * 0.96f, 1f, drawShadow: true);

        int lineH = Game1.smallFont.LineSpacing;
        if (_isCompactLayout)
        {
            int centeredY = _topBarRect.Y + Math.Max(2, (_topBarRect.Height - lineH) / 2);
            DrawCenteredPreMeasured(b, _topBarTitleFitted, _topBarRect.Center.X, centeredY, new Color(76, 38, 16));
            return;
        }

        int firstY = _topBarRect.Y + Math.Max(8, (_topBarRect.Height - lineH * 2 - 4) / 2);
        DrawCenteredPreMeasured(b, _topBarTitleFitted, _topBarRect.Center.X, firstY, new Color(76, 38, 16));
        DrawCenteredPreMeasured(b, _topBarControlsFitted, _topBarRect.Center.X, firstY + lineH + 4, new Color(96, 64, 34));
    }

    private void DrawSelectionCounterPill(SpriteBatch b)
    {
        int vw = Game1.uiViewport.Width;
        int lineH = Game1.smallFont.LineSpacing;
        int pillW = _pillW;
        int pillH = _pillH;
        int topSafe = TopContentBottom + 8;

        int px;
        int py;
        if (_selectedRect != Rectangle.Empty)
        {
            Rectangle selUi = WorldRectToUiRect(_selectedRect);
            px = Math.Clamp(selUi.Center.X - pillW / 2, 12, Math.Max(12, vw - pillW - 12));
            py = selUi.Y - pillH - 10;
            if (py < topSafe)
                py = selUi.Bottom + 10;
            if (py + pillH > _bottomBarRect.Y - 8)
                py = topSafe;
        }
        else
        {
            px = Math.Clamp((vw - pillW) / 2, 12, Math.Max(12, vw - pillW - 12));
            py = Math.Max(topSafe, _bottomBarRect.Y - pillH - 10);
        }

        Rectangle pillRect = new(px, py, pillW, pillH);

        // v9.2.1 Hard 0-overlap guarantee against _legendRect across 1080p, 720p, 140% UI scale & Android:
        // shift right of legend if space allows, otherwise relocate cleanly to topSafe (above the legend).
        if (_legendRect != Rectangle.Empty && pillRect.Intersects(_legendRect))
        {
            int rightX = Math.Max((vw - pillW) / 2, _legendRect.Right + 10);
            if (rightX + pillW <= vw - 12)
            {
                pillRect.X = rightX;
            }
            else
            {
                pillRect.X = Math.Clamp((vw - pillW) / 2, 12, Math.Max(12, vw - pillW - 12));
                pillRect.Y = topSafe;
            }
        }

        Color border = _pillIsError ? new Color(255, 148, 128) : new Color(168, 246, 178);
        b.Draw(Game1.staminaRect, pillRect, OverlayDarkBg);
        DrawRectBorder(b, pillRect, border, 2);

        DrawCenteredPreMeasured(b, _pillCountFitted, pillRect.Center.X, pillRect.Y + 7, _pillIsError ? new Color(255, 196, 184) : Color.White);
        if (_pillHasWarning)
            DrawCenteredPreMeasured(b, _pillSubFitted, pillRect.Center.X, pillRect.Y + 9 + lineH, OverlayWarmText);
    }

    private void DrawBottomControlBar(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _bottomBarRect.X, _bottomBarRect.Y, _bottomBarRect.Width, _bottomBarRect.Height,
            new Color(248, 234, 204) * 0.97f, 1f, drawShadow: true);

        DrawNativeButton(b, _zoomOutBtn, _btnZoomOutMeasured, new Color(238, 224, 192), enabled: _currentZoom > MinZoom + 0.01f, bold: true, mx, my);
        DrawNativeButton(b, _zoomInBtn, _btnZoomInMeasured, new Color(238, 224, 192), enabled: _currentZoom < MaxZoom - 0.01f, bold: true, mx, my);

        DrawCenteredPreMeasured(b, _zoomLabelMeasured, _zoomLabelRect.Center.X,
            _zoomLabelRect.Y + (_zoomLabelRect.Height - Game1.smallFont.LineSpacing) / 2 + 1,
            new Color(76, 38, 16));

        if (_centerBtn != Rectangle.Empty)
            DrawNativeButton(b, _centerBtn, _btnCenterMeasured, new Color(214, 232, 250), enabled: true, bold: false, mx, my);

        if (_isInspectOnlyMode)
        {
            DrawNativeButton(b, _cancelBtn, _btnCancelMeasured, new Color(244, 208, 200), enabled: true, bold: true, mx, my);
            return;
        }

        PreMeasuredText modeLabel = _isPanMode ? _btnModePanMeasured : _btnModeSelectMeasured;
        Color modeTint = _isPanMode ? new Color(206, 232, 255) : new Color(214, 246, 206);
        DrawNativeButton(b, _modeToggleBtn, modeLabel, modeTint, enabled: true, bold: true, mx, my);

        DrawNativeButton(b, _clearBtn, _btnClearMeasured, new Color(252, 230, 178), enabled: true, bold: false, mx, my);
        DrawNativeButton(b, _cancelBtn, _btnCancelMeasured, new Color(244, 208, 200), enabled: true, bold: false, mx, my);

        bool canConfirm = CanConfirmSelection();
        DrawNativeButton(b, _confirmBtn, _btnConfirmMeasured,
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

    private static void DrawPillLabel(SpriteBatch b, PreMeasuredText measured, Point pos, Color bg, Color fg)
    {
        if (string.IsNullOrEmpty(measured.Text))
            return;
        Rectangle r = new(pos.X - 8, pos.Y - 3, (int)Math.Ceiling(measured.Size.X) + 16, (int)Math.Ceiling(measured.Size.Y) + 6);
        b.Draw(Game1.staminaRect, r, bg);
        GrownChildUiText.Draw(b, measured.Text, Game1.smallFont, new Vector2(pos.X, pos.Y), fg, 1.0f);
    }

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, PreMeasuredText measured, Color tint, bool enabled, bool bold, int mx, int my)
    {
        bool hovered = enabled && rect.Contains(mx, my);
        Color boxTint = !enabled
            ? tint * 0.85f
            : (hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);

        Vector2 pos = new(
            (float)Math.Round(rect.X + (rect.Width - measured.Size.X) / 2f),
            (float)Math.Round(rect.Y + (rect.Height - measured.Size.Y) / 2f + 1f));
        Color textCol = !enabled ? new Color(128, 118, 108) : (bold ? new Color(62, 30, 12) : Game1.textColor);
        GrownChildUiText.Draw(b, measured.Text, Game1.smallFont, pos, textCol, 1.0f);
    }

    private static void DrawCenteredPreMeasured(SpriteBatch b, PreMeasuredText measured, int centerX, int y, Color color)
    {
        if (string.IsNullOrEmpty(measured.Text))
            return;
        GrownChildUiText.Draw(b, measured.Text, Game1.smallFont, new Vector2((float)Math.Round(centerX - measured.Size.X / 2f), y), color, 1.0f);
    }

    private static readonly Dictionary<(string Text, int Width, SpriteFont Font), string> _truncateCache = new();

    internal static void ClearStaticTextCaches() => _truncateCache.Clear();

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
