using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Menus;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.9.7 Aerial Camera & Building Footprint Placement Menu for Rancher grown children's Coop / Barn:
/// - Free aerial camera over Farm (zoom 0.55f..1.15f, WASD / Arrows / Left-Stick / Right-Drag / Android Mode Toggle pan).
/// - Live vanilla building footprint preview (Coop 6x3 + apron, Barn 7x4 + apron) with per-tile green/red buildability
///   and a golden exterior door marker.
/// - 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D, 100% PC / Gamepad / Android touch compatible.
/// - Guaranteed idempotent restoration of camera, zoom, HUD, location, and Farmer.CanMove on exit or emergency shutdown.
/// </summary>
public sealed class GrownChildRanchPlacementMenu : IClickableMenu, IGrownChildAerialCameraMenu
{
    private const float MinZoom = 0.55f;
    private const float MaxZoom = 1.15f;
    private const float DefaultAerialZoom = 0.75f;
    private const float ZoomStep = 0.10f;

    // The game's frame is 12px thick: the header's text starts just inside it
    private const int HeaderTextInset = 14;
    private const int HeaderLineGap = 2;

    private readonly Farmer _owner;
    private readonly GrownChildProfile _profile;
    private readonly GameLocation _targetLoc;
    private readonly List<(string Name, Rectangle Bounds)> _siblingTerritories = new();
    private readonly string _buildingKind; // "Coop" | "Barn" | "ChildShop" | or buildingType when moving
    private readonly bool _isShop;
    private readonly Building? _buildingToMove;
    private readonly string _buildingDisplayLabel;
    private readonly string _moveTitle = string.Empty;
    private bool IsMoveMode => _buildingToMove != null;
    private readonly int _footW;
    private readonly int _footH;
    private readonly Point _humanDoorOffset;
    private readonly Point _animalDoorOffset;
    private readonly Action<Point>? _onConfirmed;
    private readonly Action? _onAuto;
    private readonly Action? _onCancelled;

    // Shared modular aerial camera session for 100% guaranteed restoration
    private readonly GrownChildAerialCameraSession _cameraSession;
    private bool _actionCommitted;

    // Live camera & placement state
    private float _currentZoom;
    private bool _isPanMode; // Touch/Android friendly toggle: false = Place Building, true = Pan Camera
    private bool _isDraggingPan;
    private Point _lastPanMousePx;
    private Point _hoverOriginTile;
    private Point _lockedOriginTile = new(-1, -1);
    private bool _activeOriginValid;

    // Responsive UI layout rects and header texts (resolved once per layout, never per frame)
    private string _headerTitle = string.Empty;
    private string _headerControls = string.Empty;
    private Rectangle _topBarRect;
    private Rectangle _bottomBarRect;
    private Rectangle _zoomOutBtn;
    private Rectangle _zoomInBtn;
    private Rectangle _zoomLabelRect;
    private Rectangle _modeToggleBtn;
    private Rectangle _centerBtn;
    private Rectangle _autoBtn;
    private Rectangle _cancelBtn;
    private Rectangle _confirmBtn;

    public GrownChildRanchPlacementMenu(
        Farmer owner,
        GrownChildProfile profile,
        Building buildingToMove,
        Action<Point>? onConfirmed = null,
        Action? onCancelled = null)
        : this(owner, profile, buildingToMove?.buildingType.Value ?? "Shed", onConfirmed, onAuto: null, onCancelled, buildingToMove)
    {
    }

    /// <summary>v12.1.3 On a phone with the map very near, the screen is less tall than this window used to need.</summary>
    private static int LeastTall() => Math.Max(PhoneScreen.IsPhone ? 400 : 480, Game1.uiViewport.Height);

    public GrownChildRanchPlacementMenu(
        Farmer owner,
        GrownChildProfile profile,
        string buildingKind,
        Action<Point>? onConfirmed = null,
        Action? onAuto = null,
        Action? onCancelled = null,
        Building? buildingToMove = null)
        : base(0, 0, Math.Max(640, Game1.uiViewport.Width), LeastTall(), showUpperRightCloseButton: false)
    {
        _owner = owner ?? Game1.player;
        _profile = profile;
        _buildingToMove = buildingToMove;
        GameLocation? moveHostLoc = _buildingToMove != null
            ? GrownChildEstateBuilderService.FindLocationContainingBuilding(_buildingToMove, profile)
            : null;
        GameLocation? moveDestLoc = _buildingToMove != null && moveHostLoc != null
            ? GrownChildEstateBuilderService.ResolveMoveDestinationLocation(profile, _buildingToMove, moveHostLoc)
            : moveHostLoc;
        _isShop = _buildingToMove == null && buildingKind == ShopHouse.Kind || ShopHouse.IsOne(_buildingToMove);
        _targetLoc = moveDestLoc
            ?? (_isShop ? ShopHouse.HomeMap(profile) : null)
            ?? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile)
            ?? Game1.getFarm()
            ?? throw new InvalidOperationException("Target territory location is not loaded.");
        bool isCrossMapMove = _buildingToMove != null
            && moveHostLoc != null
            && !ReferenceEquals(_targetLoc, moveHostLoc)
            && !string.Equals(_targetLoc.NameOrUniqueName, moveHostLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
        _buildingKind = _buildingToMove != null
            ? (_buildingToMove.buildingType.Value ?? buildingKind ?? "Shed")
            : _isShop ? ShopHouse.Kind : (string.Equals(buildingKind, "Barn", StringComparison.OrdinalIgnoreCase) ? "Barn" : "Coop");
        _buildingDisplayLabel = _buildingToMove != null
            ? GrownChildEstateBuilderService.GetLocalizedBuildingName(_buildingToMove)
            : I18n.Get(_isShop ? "grown_child.ranch_place.building.shop" : _buildingKind == "Barn" ? "grown_child.ranch_place.building.barn" : "grown_child.ranch_place.building.coop");
        // v9.1.1 (Q01): when the camera opens on a map that is not the child's territory (e.g. the Farm while the
        // territory does not allow buildings), the title names that map up front.
        if (_buildingToMove != null)
        {
            var childTerr = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            bool onOtherMap = childTerr == null
                || (!ReferenceEquals(childTerr, _targetLoc)
                    && !string.Equals(childTerr.NameOrUniqueName, _targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase));
            _moveTitle = onOtherMap
                ? I18n.Get("grown_child.estate.move_title_on_map", new
                {
                    childName = profile.DisplayName,
                    buildingName = _buildingDisplayLabel,
                    location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(_targetLoc, _targetLoc.NameOrUniqueName)
                })
                : I18n.Get("grown_child.estate.move_title", new { childName = profile.DisplayName, buildingName = _buildingDisplayLabel });
        }
        _onConfirmed = onConfirmed;
        _onAuto = onAuto;
        _onCancelled = onCancelled;

        // Snapshot sibling territories on the same map once (0 per-frame allocations in draw)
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

        if (_buildingToMove != null)
        {
            _footW = Math.Max(1, _buildingToMove.tilesWide.Value);
            _footH = Math.Max(1, _buildingToMove.tilesHigh.Value);
            _humanDoorOffset = _buildingToMove.humanDoor.Value;
            _animalDoorOffset = _buildingToMove.animalDoor.Value;
        }
        else if (_isShop)
        {
            (_footW, _footH, _humanDoorOffset, _animalDoorOffset) = (ShopHouse.Cols, ShopHouse.Rows, ShopHouse.Door, new Point(-1, -1));
        }
        else
        {
            GrownChildRanchService.GetRanchFootprint(_buildingKind, out _footW, out _footH, out _humanDoorOffset, out _animalDoorOffset);
        }

        // Snapshot full camera & UI state via shared modular aerial camera session BEFORE modifying anything
        _cameraSession = new GrownChildAerialCameraSession(_owner, _targetLoc);

        Point focusTile = ResolveInitialFocusTile();
        _hoverOriginTile = new Point(Math.Max(2, focusTile.X - _footW / 2), Math.Max(4, focusTile.Y - _footH / 2));

        // Pre-select current origin in same-map Move mode, or a clear suggested spot in Cross-Map Move / Ranch build mode
        if (_buildingToMove != null && !isCrossMapMove)
        {
            _lockedOriginTile = new Point(_buildingToMove.tileX.Value, _buildingToMove.tileY.Value);
            _activeOriginValid = IsPatchValidForTerritoryAndSiblings(_lockedOriginTile.X, _lockedOriginTile.Y, out _);
            focusTile = new Point(_lockedOriginTile.X + _footW / 2, _lockedOriginTile.Y + _footH / 2);
        }
        else if (_buildingToMove != null && isCrossMapMove)
        {
            if (GrownChildEstateBuilderService.TryFindClearEstateSpot(_targetLoc, _profile, _footW, _footH, out Point moveSuggested, ignoreBuilding: _buildingToMove)
                && IsPatchValidForTerritoryAndSiblings(moveSuggested.X, moveSuggested.Y, out _))
            {
                _lockedOriginTile = moveSuggested;
                _activeOriginValid = true;
                focusTile = new Point(moveSuggested.X + _footW / 2, moveSuggested.Y + _footH / 2);
            }
        }
        else if (!_isShop && _profile.PendingRanchTileX >= 0 && _profile.PendingRanchTileY >= 0
            && IsPatchValidForTerritoryAndSiblings(_profile.PendingRanchTileX, _profile.PendingRanchTileY, out _))
        {
            _lockedOriginTile = new Point(_profile.PendingRanchTileX, _profile.PendingRanchTileY);
            _activeOriginValid = true;
            focusTile = new Point(_lockedOriginTile.X + _footW / 2, _lockedOriginTile.Y + _footH / 2);
        }
        else if (_buildingKind == "Barn"
            && GrownChildRanchService.TryFindOrderedBarnSpotBesideCoop(_targetLoc, _profile, _footW, _footH, out Point orderedBarn)
            && IsPatchValidForTerritoryAndSiblings(orderedBarn.X, orderedBarn.Y, out _))
        {
            _lockedOriginTile = orderedBarn;
            _activeOriginValid = true;
            focusTile = new Point(orderedBarn.X + _footW / 2, orderedBarn.Y + _footH / 2);
        }
        else if (GrownChildRanchService.TryFindClearRanchSpot(_targetLoc, focusTile, _footW, _footH, out Point suggested, ignoreCharactersAndAnimals: false, profile: _profile)
            && IsPatchValidForTerritoryAndSiblings(suggested.X, suggested.Y, out _))
        {
            _lockedOriginTile = suggested;
            _activeOriginValid = true;
            focusTile = new Point(suggested.X + _footW / 2, suggested.Y + _footH / 2);
        }

        _currentZoom = Math.Clamp(DefaultAerialZoom, MinZoom, MaxZoom);
        ApplyZoomAndCenterOnWorldPixel(_currentZoom, new Vector2(focusTile.X * 64f + 32f, focusTile.Y * 64f + 32f));
        RecalculateLayout();
    }

    private bool IsPatchValidForTerritoryAndSiblings(int ox, int oy, out string? conflictSibling)
    {
        conflictSibling = null;
        // v9.3.10 (A2b): 1-to-1 parity with the host (build / move both ignore wandering animals and NPCs, which walk away)
        if (!GrownChildRanchService.IsPatchClearForRanchBuilding(_targetLoc, ox, oy, _footW, _footH, _buildingToMove, ignoreCharactersAndAnimals: true, ownerChildNpcId: _profile.ChildNpcId))
            return false;

        Rectangle footRect = new(ox, oy, _footW, _footH + 1);
        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(_targetLoc.NameOrUniqueName, footRect, _profile.ChildNpcId, out conflictSibling))
            return false;

        // v9.2.1 Always enforce house-door and mailbox safety margin in preview (1-to-1 parity with Host validation)
        for (int dy = 0; dy < _footH + 1; dy++)
        {
            for (int dx = 0; dx < _footW; dx++)
            {
                if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(_targetLoc, _profile, ox + dx, oy + dy))
                    return false;
            }
        }

        if (!_isShop
            && _profile.Territory != null
            && _profile.Territory.HasBounds
            && string.Equals(_targetLoc.NameOrUniqueName, _profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            for (int dy = 0; dy < _footH + 1; dy++)
            {
                for (int dx = 0; dx < _footW; dx++)
                {
                    if (!GrownChildTerritoryHelper.IsTileInsideTerritory(_profile, new Point(ox + dx, oy + dy)))
                        return false;
                }
            }
        }

        return true;
    }

    private Point ResolveInitialFocusTile()
    {
        if (_buildingToMove != null
            && _targetLoc.buildings != null
            && _targetLoc.buildings.Contains(_buildingToMove))
            return new Point(_buildingToMove.tileX.Value + _footW / 2, _buildingToMove.tileY.Value + _footH / 2);

        // a shop goes beside the home, on any free land of that map
        if (_isShop)
            return GrownChildIndependenceService.GetCottageDoorExteriorTile(_profile);

        if (_profile.PendingRanchTileX >= 0 && _profile.PendingRanchTileY >= 0)
            return new Point(_profile.PendingRanchTileX + _footW / 2, _profile.PendingRanchTileY + _footH / 2);

        if (_buildingKind == "Barn")
        {
            if (GrownChildRanchService.TryFindOrderedBarnSpotBesideCoop(_targetLoc, _profile, _footW, _footH, out Point orderedBarnFocus))
                return new Point(orderedBarnFocus.X + _footW / 2, orderedBarnFocus.Y + _footH / 2);
            if (GrownChildRanchService.TryResolveOwnedRanchBuilding(_profile, "Coop", out var coopLoc, out var existingCoop, currentTerritoryOnly: false)
                && existingCoop != null
                && coopLoc != null
                && (ReferenceEquals(coopLoc, _targetLoc)
                    || string.Equals(coopLoc.NameOrUniqueName, _targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
                return new Point(existingCoop.tileX.Value + 3, existingCoop.tileY.Value + 3);
        }

        bool targetIsCurrentTerritory = string.Equals(
            _targetLoc.NameOrUniqueName,
            _profile.EffectiveTerritoryLocationName,
            StringComparison.OrdinalIgnoreCase);
        if (targetIsCurrentTerritory)
        {
            Point workAnchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(_profile);
            if (workAnchor != Point.Zero)
                return new Point(workAnchor.X, workAnchor.Y + 2);
        }

        string homeExt = GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(_profile);
        if (string.Equals(_targetLoc.NameOrUniqueName, homeExt, StringComparison.OrdinalIgnoreCase))
        {
            Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(_profile);
            if (porch != Point.Zero)
                return new Point(porch.X, porch.Y + 2);
        }

        if (_targetLoc is Farm mainFarm)
            return GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, _owner, null, _profile.SlotIndex);

        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;
        return new Point(mapW / 2, mapH / 2);
    }

    private Point GetActiveOriginTile()
    {
        return _lockedOriginTile.X >= 0 && _lockedOriginTile.Y >= 0
            ? _lockedOriginTile
            : _hoverOriginTile;
    }

    private void ApplyZoomAndCenterOnWorldPixel(float newZoom, Vector2 worldCenterPixel)
    {
        _currentZoom = Math.Clamp((float)Math.Round(newZoom, 2), MinZoom, MaxZoom);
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

    private void CenterCameraOnHome()
    {
        Point focusTile = ResolveInitialFocusTile();
        Vector2 worldPx = new((focusTile.X + 0.5f) * Game1.tileSize, (focusTile.Y + 0.5f) * Game1.tileSize);
        Game1.viewport.X = (int)Math.Round(worldPx.X - Game1.viewport.Width / 2f);
        Game1.viewport.Y = (int)Math.Round(worldPx.Y - Game1.viewport.Height / 2f);
        ClampViewportToFarm();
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

    private Point GetOriginTileAtCurrentMouse()
    {
        int wx = Game1.viewport.X + Game1.getMouseX(ui_scale: false);
        int wy = Game1.viewport.Y + Game1.getMouseY(ui_scale: false);
        int mapW = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerWidth : 80;
        int mapH = _targetLoc.map?.Layers?.Count > 0 ? _targetLoc.map.Layers[0].LayerHeight : 65;
        int cursorTx = (int)Math.Floor(wx / 64f);
        int cursorTy = (int)Math.Floor(wy / 64f);
        int ox = Math.Clamp(cursorTx - _footW / 2, 0, Math.Max(0, mapW - _footW));
        int oy = Math.Clamp(cursorTy - _footH / 2, 0, Math.Max(0, mapH - _footH - 1));
        return new Point(ox, oy);
    }

    private void RecalculateLayout()
    {
        int vw = Math.Max(640, Game1.uiViewport.Width);
        int vh = LeastTall();
        xPositionOnScreen = 0;
        yPositionOnScreen = 0;
        width = vw;
        height = vh;

        int barMarginX = Math.Clamp(vw / 32, 14, 36);
        int wideBarW = vw - barMarginX * 2;

        // Header: both lines keep their full size while the screen allows it, and stay inside the wooden frame
        _headerTitle = ResolveHeaderTitle();
        _headerControls = I18n.Get("grown_child.ranch_place.controls");
        float headerTextW = Math.Max(Game1.smallFont.MeasureString(_headerTitle).X, Game1.smallFont.MeasureString(_headerControls).X);
        int topW = Math.Clamp((int)Math.Ceiling(headerTextW) + 44, Math.Min(940, wideBarW), wideBarW);
        int topH = Game1.smallFont.LineSpacing * 2 + HeaderLineGap + HeaderTextInset * 2;
        _topBarRect = new Rectangle((vw - topW) / 2, 12, topW, topH);

        int btnH = 48;
        int pad = 12;
        int gap = 8;

        int zoomBtnW = 48;
        int zoomLblW = 62;
        string modeLongest = MeasureLonger(I18n.Get("grown_child.ranch_place.mode_place"), I18n.Get("grown_child.farm_zone.mode_pan"));
        int modeW = ButtonWidthFor(modeLongest);
        int confirmW = ButtonWidthFor(I18n.Get("grown_child.ranch_place.btn_confirm"));
        int cancelW = ButtonWidthFor(I18n.Get("grown_child.farm_zone.btn_cancel"));
        int autoW = IsMoveMode ? 0 : ButtonWidthFor(I18n.Get("grown_child.ranch_place.btn_auto"));
        int centerW = ButtonWidthFor(I18n.Get("grown_child.qol.btn.center_home"));

        int gapCount = IsMoveMode ? 2 : 3;
        int leftGroupW = zoomBtnW * 2 + zoomLblW + 8 + gap + 4 + modeW;
        int totalRight = confirmW + cancelW + autoW + centerW + gap * gapCount;
        int oneRowW = pad * 2 + leftGroupW + gap + 4 + totalRight;

        // One row while every label fits at full size; otherwise two rows, like the territory painter
        int botW = Math.Clamp(oneRowW, Math.Min(1080, wideBarW), wideBarW);
        bool twoRows = oneRowW > botW;
        int botH = twoRows ? btnH * 2 + gap + 20 : 68;
        _bottomBarRect = new Rectangle((vw - botW) / 2, vh - botH - 12, botW, botH);
        int zoomRowY = twoRows ? _bottomBarRect.Y + 10 : _bottomBarRect.Y + (_bottomBarRect.Height - btnH) / 2;
        int btnY = twoRows ? zoomRowY + btnH + gap : zoomRowY;

        _zoomOutBtn = new Rectangle(_bottomBarRect.X + pad, zoomRowY, zoomBtnW, btnH);
        _zoomLabelRect = new Rectangle(_zoomOutBtn.Right + 4, zoomRowY, zoomLblW, btnH);
        _zoomInBtn = new Rectangle(_zoomLabelRect.Right + 4, zoomRowY, zoomBtnW, btnH);
        _modeToggleBtn = new Rectangle(_zoomInBtn.Right + gap + 4, zoomRowY, modeW, btnH);

        int rightAvail = Math.Max(260, twoRows ? botW - pad * 2 : botW - pad * 2 - leftGroupW - gap - 4);
        if (totalRight > rightAvail)
        {
            float scale = rightAvail / (float)totalRight;
            confirmW = Math.Max(88, (int)(confirmW * scale));
            cancelW = Math.Max(72, (int)(cancelW * scale));
            if (!IsMoveMode) autoW = Math.Max(78, (int)(autoW * scale));
            centerW = Math.Max(80, rightAvail - confirmW - cancelW - autoW - gap * gapCount);
        }

        _confirmBtn = new Rectangle(_bottomBarRect.Right - pad - confirmW, btnY, confirmW, btnH);
        _cancelBtn = new Rectangle(_confirmBtn.X - gap - cancelW, btnY, cancelW, btnH);
        if (IsMoveMode)
        {
            _autoBtn = Rectangle.Empty;
            _centerBtn = new Rectangle(_cancelBtn.X - gap - centerW, btnY, centerW, btnH);
        }
        else
        {
            _autoBtn = new Rectangle(_cancelBtn.X - gap - autoW, btnY, autoW, btnH);
            _centerBtn = new Rectangle(_autoBtn.X - gap - centerW, btnY, centerW, btnH);
        }
    }

    private string ResolveHeaderTitle()
    {
        if (!IsMoveMode)
            return _isShop ? I18n.Get("grown_child.ranch_place.title.shop", new { childName = _profile.DisplayName })
                : I18n.Get("grown_child.ranch_place.title", new { childName = _profile.DisplayName, building = _buildingDisplayLabel });

        return !string.IsNullOrEmpty(_moveTitle)
            ? _moveTitle
            : I18n.Get("grown_child.estate.move_title", new { childName = _profile.DisplayName, buildingName = _buildingDisplayLabel });
    }

    /// <summary>Width that shows a label at full size with clear space between the letters and the frame.</summary>
    private static int ButtonWidthFor(string label)
    {
        return Math.Max(72, (int)Math.Ceiling(Game1.smallFont.MeasureString(label ?? string.Empty).X) + 30);
    }

    private static string MeasureLonger(string a, string b)
    {
        return Game1.smallFont.MeasureString(a).X >= Game1.smallFont.MeasureString(b).X ? a : b;
    }

    private bool IsInsideUiBars(int uiX, int uiY)
    {
        return _topBarRect.Contains(uiX, uiY) || _bottomBarRect.Contains(uiX, uiY);
    }

    public void EnsureCameraRestored()
    {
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
        if (key == Keys.Enter && _lockedOriginTile.X >= 0 && _activeOriginValid)
        {
            ConfirmAndClose();
            return;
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
                _isPanMode = !_isPanMode;
                _isDraggingPan = false;
                Game1.playSound("shwip");
                return;
            case Buttons.X:
                // v9.3.10 (A2a): "Auto" only exists when ordering a new Coop / Barn. In Move mode it must never fire
                // (it used to dispatch a brand-new Coop order to Robin for the building being moved).
                if (IsMoveMode)
                {
                    Game1.playSound("cancel");
                    return;
                }
                AutoPlaceAndClose();
                return;
            case Buttons.Start:
                if (_lockedOriginTile.X >= 0 && _activeOriginValid)
                    ConfirmAndClose();
                else
                    Game1.playSound("cancel");
                return;
            case Buttons.A:
                if (!_isPanMode)
                {
                    Point picked = GetOriginTileAtCurrentMouse();
                    bool valid = IsPatchValidForTerritoryAndSiblings(picked.X, picked.Y, out string? sibConflict);
                    if (valid)
                    {
                        if (_lockedOriginTile == picked && _activeOriginValid)
                            ConfirmAndClose();
                        else
                        {
                            _lockedOriginTile = picked;
                            _activeOriginValid = true;
                            Game1.playSound("dwop");
                        }
                    }
                    else
                    {
                        Game1.playSound("cancel");
                        if (!string.IsNullOrEmpty(sibConflict))
                            Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = sibConflict }), HUDMessage.error_type));
                    }
                }
                return;
        }
        base.receiveGamePadButton(b);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_zoomOutBtn.Contains(x, y)) { AdjustZoom(-ZoomStep); return; }
        if (_zoomInBtn.Contains(x, y)) { AdjustZoom(ZoomStep); return; }
        if (_centerBtn != Rectangle.Empty && _centerBtn.Contains(x, y)) { CenterCameraOnHome(); return; }
        if (_modeToggleBtn.Contains(x, y))
        {
            _isPanMode = !_isPanMode;
            _isDraggingPan = false;
            Game1.playSound("shwip");
            return;
        }
        if (!IsMoveMode && _autoBtn.Contains(x, y)) { AutoPlaceAndClose(); return; }
        if (_cancelBtn.Contains(x, y)) { CancelAndClose(); return; }
        if (_confirmBtn.Contains(x, y))
        {
            if (_lockedOriginTile.X >= 0 && _activeOriginValid)
                ConfirmAndClose();
            else
                Game1.playSound("cancel");
            return;
        }

        if (IsInsideUiBars(x, y))
            return;

        if (_isPanMode)
        {
            _isDraggingPan = true;
            _lastPanMousePx = new Point(Game1.getMouseX(ui_scale: false), Game1.getMouseY(ui_scale: false));
            return;
        }

        // Select / lock building placement origin in territory (respecting TerritoryBounds & sibling anti-overlap)
        Point picked = GetOriginTileAtCurrentMouse();
        bool valid = IsPatchValidForTerritoryAndSiblings(picked.X, picked.Y, out string? sibConflict);
        if (valid)
        {
            _lockedOriginTile = picked;
            _activeOriginValid = true;
            Game1.playSound("dwop");
        }
        else
        {
            if (_lockedOriginTile.X < 0)
            {
                _lockedOriginTile = picked;
                _activeOriginValid = false;
            }
            Game1.playSound("cancel");
            if (!string.IsNullOrEmpty(sibConflict))
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = sibConflict }), HUDMessage.error_type));
        }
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
        }
    }

    public override void releaseLeftClick(int x, int y)
    {
        _isDraggingPan = false;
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

        float dtScale = Math.Clamp((float)time.ElapsedGameTime.TotalSeconds * 60f, 0.25f, 3.0f);
        float panSpeed = (16f / Math.Max(0.5f, _currentZoom)) * dtScale;

        KeyboardState kb = Game1.GetKeyboardState();
        float moveX = 0f;
        float moveY = 0f;
        if (kb.IsKeyDown(Keys.W) || kb.IsKeyDown(Keys.Up) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveUpButton)) moveY -= 1f;
        if (kb.IsKeyDown(Keys.S) || kb.IsKeyDown(Keys.Down) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveDownButton)) moveY += 1f;
        if (kb.IsKeyDown(Keys.A) || kb.IsKeyDown(Keys.Left) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveLeftButton)) moveX -= 1f;
        if (kb.IsKeyDown(Keys.D) || kb.IsKeyDown(Keys.Right) || Game1.isOneOfTheseKeysDown(kb, Game1.options.moveRightButton)) moveX += 1f;

        if (Game1.options.gamepadControls)
        {
            GamePadState pad = Game1.input.GetGamePadState();
            if (Math.Abs(pad.ThumbSticks.Left.X) > 0.2f) moveX += pad.ThumbSticks.Left.X;
            if (Math.Abs(pad.ThumbSticks.Left.Y) > 0.2f) moveY -= pad.ThumbSticks.Left.Y;
        }

        if (Math.Abs(moveX) > 0.01f || Math.Abs(moveY) > 0.01f)
            PanViewportPixels((int)Math.Round(moveX * panSpeed), (int)Math.Round(moveY * panSpeed));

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

        _hoverOriginTile = GetOriginTileAtCurrentMouse();
    }

    private bool IsAuthorizedOwner()
    {
        return _profile != null
            && (_profile.OwnerFarmerId == _owner.UniqueMultiplayerID
                || (!Game1.IsMultiplayer && Context.IsMainPlayer));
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

        // Re-validate live tile footprint before confirming so Co-op farm changes while menu was open are respected
        string? sibConflict = null;
        if (_lockedOriginTile.X < 0
            || !IsPatchValidForTerritoryAndSiblings(_lockedOriginTile.X, _lockedOriginTile.Y, out sibConflict))
        {
            _activeOriginValid = false;
            Game1.playSound("cancel");
            if (!string.IsNullOrEmpty(sibConflict))
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = sibConflict }), HUDMessage.error_type));
            return;
        }

        _actionCommitted = true;
        Point chosen = _lockedOriginTile;
        Game1.playSound("coin");

        // Close & restore location FIRST so indoor child reaction bubbles fire cleanly!
        exitThisMenuNoSound();

        if (_buildingToMove != null)
        {
            GrownChildEstateBuilderService.Instance.ApplyMoveOwnedBuilding(
                _profile,
                _buildingToMove,
                chosen,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }
        else if (!_isShop)
        {
            GrownChildRanchService.Instance.ApplyRanchPlacementAndDispatchToRobin(
                _profile,
                _buildingKind,
                chosen,
                useAutoSpot: false,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }

        try { _onConfirmed?.Invoke(chosen); }
        catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][RanchPlace] Confirm callback failed: {ex}", LogLevel.Error); }
    }

    private void AutoPlaceAndClose()
    {
        if (_actionCommitted || IsMoveMode)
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

        if (!_isShop)
        {
            GrownChildRanchService.Instance.ApplyRanchPlacementAndDispatchToRobin(
                _profile,
                _buildingKind,
                new Point(-1, -1),
                useAutoSpot: true,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }

        try { _onAuto?.Invoke(); }
        catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][RanchPlace] Auto-spot callback failed: {ex}", LogLevel.Error); }
    }

    private void CancelAndClose()
    {
        if (_actionCommitted)
            return;
        _actionCommitted = true;
        Game1.playSound("bigDeSelect");
        exitThisMenuNoSound();
        try { _onCancelled?.Invoke(); }
        catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][RanchPlace] Cancel callback failed: {ex}", LogLevel.Error); }
    }

    public override void draw(SpriteBatch b)
    {
        int mx = Game1.getMouseX(ui_scale: true);
        int my = Game1.getMouseY(ui_scale: true);

        // 0A. Sibling territories on the same map (soft orange/red anti-overlap overlay)
        for (int i = 0; i < _siblingTerritories.Count; i++)
        {
            Rectangle sibUi = WorldRectToUiRect(_siblingTerritories[i].Bounds);
            b.Draw(Game1.staminaRect, sibUi, new Color(236, 112, 54) * 0.28f);
            DrawRectBorder(b, sibUi, new Color(255, 138, 72) * 0.90f, 3);
        }

        // 0B. Own assigned territory border if configured on this map
        if (_profile.Territory != null
            && _profile.Territory.HasBounds
            && string.Equals(_targetLoc.NameOrUniqueName, _profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            Rectangle ownUi = WorldRectToUiRect(_profile.Territory.GetBoundsRect());
            b.Draw(Game1.staminaRect, ownUi, new Color(84, 212, 224) * 0.10f);
            DrawRectBorder(b, ownUi, new Color(112, 232, 246) * 0.90f, 3);
        }

        // 1. Hover ghost footprint when moving mouse over territory (distinct translucent preview)
        if (!IsInsideUiBars(mx, my) && !_isPanMode && _hoverOriginTile != _lockedOriginTile)
        {
            DrawBuildingFootprint(b, _hoverOriginTile, isLocked: false);
        }

        // 2. Locked / chosen footprint (bright green/red tiles + golden door marker)
        if (_lockedOriginTile.X >= 0 && _lockedOriginTile.Y >= 0)
        {
            DrawBuildingFootprint(b, _lockedOriginTile, isLocked: true);
        }

        // 3. Top Header Bar
        DrawTopHeaderBar(b);

        // 4. Status pill near active footprint
        DrawFootprintStatusPill(b);

        // 5. Bottom Control Bar
        DrawBottomControlBar(b, mx, my);

        drawMouse(b);
    }

    // v9.3.10 (A2c): per-footprint validation cache so draw() never re-scans clumps / furniture / animals / characters for
    // every tile on every frame. Recomputed only when the origin changes, or every FootprintCacheTicks for live changes.
    private const ulong FootprintCacheTicks = 15;
    private readonly bool[][] _footprintTileOk = new bool[2][];
    private readonly Point[] _footprintCacheOrigin = { new(int.MinValue, int.MinValue), new(int.MinValue, int.MinValue) };
    private readonly ulong[] _footprintCacheTick = new ulong[2];
    private Point _pillCacheOrigin = new(int.MinValue, int.MinValue);
    private ulong _pillCacheTick;
    private bool _pillCacheValid;

    private bool[] GetFootprintTileValidity(Point origin, bool isLocked)
    {
        int slot = isLocked ? 1 : 0;
        int count = _footW * (_footH + 1);
        ulong now = ModEntry.CurrentTick;
        var cached = _footprintTileOk[slot];
        if (cached != null
            && cached.Length == count
            && _footprintCacheOrigin[slot] == origin
            && now - _footprintCacheTick[slot] < FootprintCacheTicks)
        {
            return cached;
        }

        cached = cached != null && cached.Length == count ? cached : new bool[count];
        bool enforceOwnBounds = _profile.Territory != null
            && _profile.Territory.HasBounds
            && string.Equals(_targetLoc.NameOrUniqueName, _profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);
        for (int dy = 0; dy < _footH + 1; dy++)
        {
            bool isApronRow = dy == _footH;
            for (int dx = 0; dx < _footW; dx++)
            {
                int tx = origin.X + dx;
                int ty = origin.Y + dy;
                Point pt = new(tx, ty);
                bool insideOwn = !enforceOwnBounds || GrownChildTerritoryHelper.IsTileInsideTerritory(_profile, pt);
                bool hitsSibling = false;
                for (int s = 0; s < _siblingTerritories.Count; s++)
                {
                    if (_siblingTerritories[s].Bounds.Contains(pt))
                    {
                        hitsSibling = true;
                        break;
                    }
                }
                cached[dy * _footW + dx] = insideOwn
                    && !hitsSibling
                    && !GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(_targetLoc, _profile, tx, ty)
                    && GrownChildRanchService.IsSingleTileClearForRanchBuilding(_targetLoc, tx, ty, isBuildingFootprint: !isApronRow, ignoreBuilding: _buildingToMove, ignoreCharactersAndAnimals: true, ownerChildNpcId: _profile.ChildNpcId);
            }
        }

        _footprintTileOk[slot] = cached;
        _footprintCacheOrigin[slot] = origin;
        _footprintCacheTick[slot] = now;
        return cached;
    }

    private void DrawBuildingFootprint(SpriteBatch b, Point origin, bool isLocked)
    {
        float alphaMult = isLocked ? 1.0f : 0.58f;
        bool allClear = true;
        bool[] validity = GetFootprintTileValidity(origin, isLocked);

        for (int dy = 0; dy < _footH + 1; dy++)
        {
            bool isApronRow = dy == _footH;
            for (int dx = 0; dx < _footW; dx++)
            {
                int tx = origin.X + dx;
                int ty = origin.Y + dy;
                bool tileOk = validity[dy * _footW + dx];
                if (!tileOk) allClear = false;

                bool isDoorFront = isApronRow && (dx == _humanDoorOffset.X || dx == _animalDoorOffset.X);
                Rectangle r = WorldTileToUiRect(tx, ty);

                Color fill;
                if (!tileOk)
                    fill = new Color(224, 58, 52) * (0.50f * alphaMult);
                else if (isDoorFront)
                    fill = new Color(255, 212, 68) * (0.58f * alphaMult);
                else if (isApronRow)
                    fill = new Color(102, 224, 128) * (0.30f * alphaMult);
                else
                    fill = new Color(52, 204, 84) * (0.48f * alphaMult);

                b.Draw(Game1.staminaRect, r, fill);
                DrawRectBorder(b, r, (tileOk ? Color.White : new Color(255, 176, 170)) * (0.55f * alphaMult), 1);
            }
        }

        Rectangle buildingUi = WorldRectToUiRect(new Rectangle(origin.X, origin.Y, _footW, _footH));
        Color outerBorder = allClear
            ? (isLocked ? new Color(255, 236, 98) : new Color(172, 255, 184))
            : new Color(255, 108, 92);
        DrawRectBorder(b, buildingUi, outerBorder * alphaMult, isLocked ? 3 : 2);
    }

    private void DrawTopHeaderBar(SpriteBatch b)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _topBarRect.X, _topBarRect.Y, _topBarRect.Width, _topBarRect.Height,
            new Color(250, 238, 210) * 0.96f, 1f, drawShadow: true);

        float maxW = Math.Max(180f, _topBarRect.Width - 36f);
        int firstY = _topBarRect.Y + HeaderTextInset;

        DrawCenteredFittedText(b, _headerTitle, Game1.smallFont, _topBarRect.Center.X, firstY, maxW, new Color(76, 38, 16), 0.86f);
        DrawCenteredFittedText(b, _headerControls, Game1.smallFont, _topBarRect.Center.X, firstY + Game1.smallFont.LineSpacing + HeaderLineGap, maxW, new Color(96, 64, 34), 0.82f);
    }

    private void DrawFootprintStatusPill(SpriteBatch b)
    {
        Point origin = GetActiveOriginTile();
        bool valid;
        if (_lockedOriginTile.X >= 0)
        {
            valid = _activeOriginValid;
        }
        else
        {
            // v9.3.10 (A2c): cached like the footprint tiles (recomputed on origin change or every FootprintCacheTicks)
            ulong now = ModEntry.CurrentTick;
            if (_pillCacheOrigin != origin || now - _pillCacheTick >= FootprintCacheTicks)
            {
                _pillCacheValid = IsPatchValidForTerritoryAndSiblings(origin.X, origin.Y, out _);
                _pillCacheOrigin = origin;
                _pillCacheTick = now;
            }
            valid = _pillCacheValid;
        }

        string statusKey = valid ? "grown_child.ranch_place.status_valid" : "grown_child.ranch_place.status_blocked";
        string text = I18n.Get(statusKey, new
        {
            building = _buildingDisplayLabel,
            w = _footW.ToString(),
            h = _footH.ToString(),
            x = origin.X.ToString(),
            y = origin.Y.ToString()
        });

        Vector2 sz = Game1.smallFont.MeasureString(text);
        int pillW = Math.Min(Game1.uiViewport.Width - 32, (int)Math.Ceiling(sz.X) + 28);
        int pillH = 38;

        Rectangle selUi = WorldRectToUiRect(new Rectangle(origin.X, origin.Y, _footW, _footH + 1));
        int px = Math.Clamp(selUi.Center.X - pillW / 2, 16, Math.Max(16, Game1.uiViewport.Width - pillW - 16));
        int py = selUi.Y - pillH - 10;
        if (py < _topBarRect.Bottom + 8) py = selUi.Bottom + 10;
        if (py + pillH > _bottomBarRect.Y - 8) py = _topBarRect.Bottom + 10;

        Rectangle pillRect = new(px, py, pillW, pillH);
        Color bg = valid ? new Color(34, 78, 44) * 0.92f : new Color(118, 34, 28) * 0.92f;
        Color border = valid ? new Color(168, 246, 178) : new Color(255, 148, 128);
        b.Draw(Game1.staminaRect, pillRect, bg);
        DrawRectBorder(b, pillRect, border, 2);
        DrawCenteredFittedText(b, text, Game1.smallFont, pillRect.Center.X, pillRect.Y + 6, pillW - 16, Color.White, 0.84f);
    }

    private void DrawBottomControlBar(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _bottomBarRect.X, _bottomBarRect.Y, _bottomBarRect.Width, _bottomBarRect.Height,
            new Color(248, 234, 204) * 0.97f, 1f, drawShadow: true);

        DrawNativeButton(b, _zoomOutBtn, "-", new Color(238, 224, 192), enabled: _currentZoom > MinZoom + 0.01f, bold: true, mx, my);
        DrawNativeButton(b, _zoomInBtn, "+", new Color(238, 224, 192), enabled: _currentZoom < MaxZoom - 0.01f, bold: true, mx, my);

        string zoomStr = $"{(int)Math.Round(_currentZoom * 100f)}%";
        DrawCenteredFittedText(b, zoomStr, Game1.smallFont, _zoomLabelRect.Center.X, _zoomLabelRect.Y + 11, _zoomLabelRect.Width, new Color(76, 38, 16), 0.86f);

        string modeLabel = _isPanMode
            ? I18n.Get("grown_child.farm_zone.mode_pan")
            : I18n.Get("grown_child.ranch_place.mode_place");
        Color modeTint = _isPanMode ? new Color(206, 232, 255) : new Color(214, 246, 206);
        DrawNativeButton(b, _modeToggleBtn, modeLabel, modeTint, enabled: true, bold: true, mx, my);

        if (_centerBtn != Rectangle.Empty)
            DrawNativeButton(b, _centerBtn, I18n.Get("grown_child.qol.btn.center_home"), new Color(214, 232, 250), enabled: true, bold: false, mx, my);
        if (!IsMoveMode && _autoBtn != Rectangle.Empty)
            DrawNativeButton(b, _autoBtn, I18n.Get("grown_child.ranch_place.btn_auto"), new Color(252, 230, 178), enabled: true, bold: false, mx, my);
        DrawNativeButton(b, _cancelBtn, I18n.Get("grown_child.farm_zone.btn_cancel"), new Color(244, 208, 200), enabled: true, bold: false, mx, my);

        bool canConfirm = _lockedOriginTile.X >= 0 && _activeOriginValid;
        DrawNativeButton(b, _confirmBtn, I18n.Get("grown_child.ranch_place.btn_confirm"),
            canConfirm ? new Color(188, 240, 176) : new Color(208, 202, 192),
            enabled: canConfirm, bold: true, mx, my);
    }

    private static Rectangle WorldTileToUiRect(int tileX, int tileY)
    {
        Vector2 tl = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2(tileX * 64f, tileY * 64f)));
        Vector2 br = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2((tileX + 1) * 64f, (tileY + 1) * 64f)));
        int x0 = (int)Math.Floor(tl.X);
        int y0 = (int)Math.Floor(tl.Y);
        return new Rectangle(x0, y0, Math.Max(1, (int)Math.Ceiling(br.X) - x0), Math.Max(1, (int)Math.Ceiling(br.Y) - y0));
    }

    private static Rectangle WorldRectToUiRect(Rectangle worldTileRect)
    {
        Vector2 tl = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2(worldTileRect.X * 64f, worldTileRect.Y * 64f)));
        Vector2 br = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, new Vector2(worldTileRect.Right * 64f, worldTileRect.Bottom * 64f)));
        int x0 = (int)Math.Floor(tl.X);
        int y0 = (int)Math.Floor(tl.Y);
        return new Rectangle(x0, y0, Math.Max(1, (int)Math.Ceiling(br.X) - x0), Math.Max(1, (int)Math.Ceiling(br.Y) - y0));
    }

    private static void DrawRectBorder(SpriteBatch b, Rectangle r, Color color, int thickness)
    {
        int t = Math.Max(1, thickness);
        b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, r.Width, t), color);
        b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Bottom - t, r.Width, t), color);
        b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, t, r.Height), color);
        b.Draw(Game1.staminaRect, new Rectangle(r.Right - t, r.Y, t, r.Height), color);
    }

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool enabled, bool bold, int mx, int my)
    {
        bool hovered = enabled && rect.Contains(mx, my);
        Color boxTint = !enabled
            ? tint * 0.85f
            : (hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);

        float maxW = Math.Max(20f, rect.Width - 18f);
        float rawW = Game1.smallFont.MeasureString(label).X;
        float scale = rawW > maxW ? Math.Clamp(maxW / rawW, 0.80f, 1.0f) : 1.0f;
        Vector2 sz = Game1.smallFont.MeasureString(label) * scale;
        Vector2 pos = new(rect.X + (rect.Width - sz.X) / 2f, rect.Y + (rect.Height - sz.Y) / 2f + 1f);
        Color textCol = !enabled ? new Color(128, 118, 108) : (bold ? new Color(62, 30, 12) : Game1.textColor);
        GrownChildUiText.Draw(b, label, Game1.smallFont, pos, textCol, scale);
    }

    private static void DrawCenteredFittedText(SpriteBatch b, string text, SpriteFont font, int centerX, int y, float maxWidth, Color color, float minScale)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f)
            return;
        float rawW = font.MeasureString(text).X;
        float scale = rawW > maxWidth ? Math.Clamp(maxWidth / rawW, Math.Min(minScale, 1.0f), 1.0f) : 1.0f;
        float finalW = rawW * scale;
        GrownChildUiText.Draw(b, text, font, new Vector2(centerX - finalW / 2f, y), color, scale);
    }
}
