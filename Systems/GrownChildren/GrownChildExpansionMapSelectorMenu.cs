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
/// v8.4.0 Act 3 expansion map selector: a paged, localized list of every unlocked expansion map
/// (<see cref="GrownChildTerritoryHelper.GetUnlockedExpansionLocations"/>). Picking a map opens the Robin-style aerial
/// camera (<see cref="GrownChildFarmZoneMenu"/> in TerritoryBounds mode) on that map. Mouse, keyboard and gamepad
/// (snappable components). All labels are resolved once per page change: 0 allocations per frame in draw().
/// </summary>
public sealed class GrownChildExpansionMapSelectorMenu : IClickableMenu
{
    private const int RowsPerPage = 5;
    private const int RowHeight = 72;
    private const int RowIdBase = 7300;
    private const int PrevId = 7390;
    private const int NextId = 7391;

    private readonly Farmer _owner;
    private readonly string _childNpcId;
    private readonly string _currentLocName;
    private readonly List<TerritoryLocationCandidate> _maps;
    private readonly string[] _rowLabels = new string[RowsPerPage];
    private readonly bool[] _rowIsCurrent = new bool[RowsPerPage];
    private readonly string[] _rowWarnings = new string[RowsPerPage];
    // v9.0 Row icon + colored status pill, resolved once per page (0 allocations in draw)
    private readonly GrownChildUiIcon[] _rowIcons = new GrownChildUiIcon[RowsPerPage];
    private readonly string[] _rowPillLabels = new string[RowsPerPage];
    private readonly Color[] _rowPillColors = new Color[RowsPerPage];
    private readonly Vector2[] _rowPillSizes = new Vector2[RowsPerPage];
    // v9.0.0 Crisp typography: name, status pill and Rancher warning are drawn at 1.0 and truncated once per
    // page / layout change (cached below), never shrunk.
    private readonly string[] _rowLabelsFit = new string[RowsPerPage];
    private readonly string[] _rowWarningsFit = new string[RowsPerPage];
    private readonly bool[] _rowShowPill = new bool[RowsPerPage];
    private string _titleFit = string.Empty;
    private string _subtitleFit = string.Empty;
    private string _pageTextFit = string.Empty;
    private const int RowIconSize = 36;
    // v9.1.1 (Q01/Q06): career-aware warnings for every career + confirmation before picking a risky map
    private readonly bool _isFisher;
    private readonly string _noBuildingsWarning;
    private readonly string _fisherIsolatedWarning;
    private readonly bool[] _rowNeedsConfirm = new bool[RowsPerPage];
    private readonly ClickableComponent[] _rows = new ClickableComponent[RowsPerPage];
    private readonly ClickableTextureComponent _prevArrow;
    private readonly ClickableTextureComponent _nextArrow;
    private readonly string _title;
    private readonly string _subtitle;
    private string _pageText = string.Empty;
    private int _page;
    private bool _dispatched;

    private int PageCount => Math.Max(1, (_maps.Count + RowsPerPage - 1) / RowsPerPage);

    /// <summary>
    /// Opens the right territory flow for <paramref name="profile"/>: the map selector when the child is an
    /// independent Act 3 child with 2 or more unlocked expansion maps (v8.4.0: also while living in an existing house,
    /// the host relocates the home after the move), otherwise the aerial TerritoryBounds camera directly on the
    /// current territory map (previous behavior).
    /// </summary>
    public static void OpenTerritoryZoneFlow(Farmer owner, GrownChildProfile profile)
    {
        if (owner == null || profile == null)
            return;

        if (profile.IsIndependent && profile.IsExpansionActive)
        {
            var maps = GrownChildTerritoryHelper.GetUnlockedExpansionLocations(owner);
            if (maps.Count >= 2)
            {
                Game1.activeClickableMenu = new GrownChildExpansionMapSelectorMenu(owner, profile, maps);
                return;
            }
        }

        if (GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) == null)
            return;
        Game1.activeClickableMenu = new GrownChildFarmZoneMenu(owner, profile, isTerritoryBoundsMode: true);
    }

    private GrownChildExpansionMapSelectorMenu(Farmer owner, GrownChildProfile profile, List<TerritoryLocationCandidate> maps)
        : base(0, 0, 0, 0, showUpperRightCloseButton: true)
    {
        _owner = owner;
        _childNpcId = profile.ChildNpcId;
        _currentLocName = profile.EffectiveTerritoryLocationName;
        _maps = maps;
        _title = I18n.Get("grown_child.territory.map_selector.title", new { childName = profile.DisplayName });
        _subtitle = I18n.Get("grown_child.territory.map_selector.subtitle");
        // v9.1.1 (Q01): warning for maps that do not allow buildings, for EVERY career (what can / cannot be built)
        string slug = GrownChildCareerRegistry.Resolve(profile).CareerI18nSlug;
        string warnKey = $"grown_child.territory.no_buildings_warn.{slug}";
        if (!I18n.Has(warnKey))
            warnKey = "grown_child.territory.no_buildings_warn.farmer";
        _noBuildingsWarning = I18n.Get(warnKey, new { childName = profile.DisplayName });
        // v9.1.1 (Q06): Fisher warning for isolated maps without fishable water
        _isFisher = profile.IsFisher;
        _fisherIsolatedWarning = _isFisher
            ? I18n.Get("grown_child.territory.fisher_isolated_warn", new { childName = profile.DisplayName })
            : string.Empty;

        for (int i = 0; i < RowsPerPage; i++)
        {
            _rows[i] = new ClickableComponent(Rectangle.Empty, $"map_row_{i}")
            {
                myID = RowIdBase + i,
                upNeighborID = i == 0 ? -99998 : RowIdBase + i - 1,
                downNeighborID = i == RowsPerPage - 1 ? PrevId : RowIdBase + i + 1
            };
        }

        _prevArrow = new ClickableTextureComponent(Rectangle.Empty, Game1.mouseCursors, new Rectangle(352, 495, 12, 11), 4f)
        {
            myID = PrevId,
            rightNeighborID = NextId,
            upNeighborID = RowIdBase + RowsPerPage - 1
        };
        _nextArrow = new ClickableTextureComponent(Rectangle.Empty, Game1.mouseCursors, new Rectangle(365, 495, 12, 11), 4f)
        {
            myID = NextId,
            leftNeighborID = PrevId,
            upNeighborID = RowIdBase + RowsPerPage - 1
        };

        // Open on the page that holds the child's current territory map
        for (int i = 0; i < _maps.Count; i++)
        {
            if (string.Equals(_maps[i].LocationName, _currentLocName, StringComparison.OrdinalIgnoreCase))
            {
                _page = i / RowsPerPage;
                break;
            }
        }

        RecalculateLayout();
        RefreshPage();

        if (Game1.options.SnappyMenus)
        {
            populateClickableComponentList();
            snapToDefaultClickableComponent();
        }
    }

    private void RecalculateLayout()
    {
        int vw = Game1.uiViewport.Width;
        int vh = Game1.uiViewport.Height;
        // Android / narrow viewports: no hard 420 px minimum, 8 px notch-safe margin on each side.
        // v9.0.0 Crisp typography: up to 880 px wide (vw - 32) so every row fits at 1.0.
        width = vw >= 640 ? Math.Min(880, vw - 32) : Math.Max(300, vw - 16);
        height = Math.Min(vh - 32, 168 + RowsPerPage * RowHeight + 72);
        xPositionOnScreen = Math.Max(0, (vw - width) / 2);
        yPositionOnScreen = Math.Max(16, (vh - height) / 2);

        int rowX = xPositionOnScreen + 40;
        int rowW = width - 80;
        int rowY = yPositionOnScreen + 140;
        for (int i = 0; i < RowsPerPage; i++)
            _rows[i].bounds = new Rectangle(rowX, rowY + i * RowHeight, rowW, RowHeight - 8);

        int arrowsY = yPositionOnScreen + height - 72;
        _prevArrow.bounds = new Rectangle(xPositionOnScreen + 40, arrowsY, 48, 44);
        _nextArrow.bounds = new Rectangle(xPositionOnScreen + width - 88, arrowsY, 48, 44);

        if (upperRightCloseButton != null)
        {
            // Keep the close button fully on screen even when the panel spans the whole narrow viewport
            int closeX = Math.Max(0, Math.Min(xPositionOnScreen + width - 36, vw - 8 - 48));
            upperRightCloseButton.bounds = new Rectangle(closeX, Math.Max(8, yPositionOnScreen - 8), 48, 48);
        }
    }

    private void RefreshPage()
    {
        _page = Math.Clamp(_page, 0, PageCount - 1);
        for (int i = 0; i < RowsPerPage; i++)
        {
            int idx = _page * RowsPerPage + i;
            if (idx < _maps.Count)
            {
                var m = _maps[idx];
                bool isCurrent = string.Equals(m.LocationName, _currentLocName, StringComparison.OrdinalIgnoreCase);
                _rowIsCurrent[i] = isCurrent;
                _rowLabels[i] = m.DisplayLabel;
                bool fisherIsolated = _isFisher && IsIsolatedWithoutFishableWater(m.LocationName);
                _rowWarnings[i] = fisherIsolated
                    ? _fisherIsolatedWarning
                    : (!m.IsBuildable ? _noBuildingsWarning : string.Empty);
                _rowNeedsConfirm[i] = !isCurrent && (fisherIsolated || !m.IsBuildable);
                ResolveRowBadge(i, m, isCurrent);
                _rows[i].visible = true;
            }
            else
            {
                _rowIsCurrent[i] = false;
                _rowLabels[i] = string.Empty;
                _rowWarnings[i] = string.Empty;
                _rowNeedsConfirm[i] = false;
                _rowIcons[i] = default;
                _rowPillLabels[i] = string.Empty;
                _rowPillSizes[i] = Vector2.Zero;
                _rows[i].visible = false;
            }
        }

        _prevArrow.visible = _page > 0;
        _nextArrow.visible = _page < PageCount - 1;
        _pageText = I18n.Get("grown_child.territory.map_selector.page", new
        {
            page = (_page + 1).ToString(),
            total = PageCount.ToString()
        });

        RefreshFittedTexts();
        RefreshGamepadNavigation();
    }

    /// <summary>
    /// v9.0 Resolves the row icon (house / building material / tropical / leaf) and the colored status pill
    /// ([Current] / [Home ready] / [Buildable] / [Tropical] / [Land only]) once per page. Host-or-client read-only.
    /// </summary>
    private void ResolveRowBadge(int row, TerritoryLocationCandidate m, bool isCurrent)
    {
        var loc = Game1.getLocationFromName(m.LocationName);
        bool hasHome = loc != null
            && GrownChildTerritoryHelper.TryFindExistingHomeInterior(loc, _childNpcId, Point.Zero, out _, out _);
        bool isTropical = m.IsGingerIsland || loc?.InIslandContext() == true;

        _rowIcons[row] = hasHome
            ? GrownChildUiIcon.FromItem(HomeIconItemId)
            : (m.IsBuildable
                ? GrownChildUiIcon.FromItem(BuildableIconItemId)
                : (isTropical ? GrownChildUiIcon.FromItem(TropicalIconItemId) : GrownChildUiIcon.FromItem(LandOnlyIconItemId)));

        string pillKey;
        if (isCurrent)
        {
            pillKey = "grown_child.territory.map_selector.pill.current";
            _rowPillColors[row] = new Color(196, 122, 26);
        }
        else if (hasHome && !m.IsBuildable)
        {
            // v9.1.1 (Q01): never hide the lack of buildings behind "Home ready"
            pillKey = "grown_child.territory.map_selector.pill.home_no_buildings";
            _rowPillColors[row] = new Color(150, 96, 40);
        }
        else if (hasHome)
        {
            pillKey = "grown_child.territory.map_selector.pill.home";
            _rowPillColors[row] = new Color(60, 128, 70);
        }
        else if (m.IsBuildable)
        {
            pillKey = "grown_child.territory.map_selector.pill.buildable";
            _rowPillColors[row] = new Color(52, 104, 160);
        }
        else if (isTropical)
        {
            pillKey = "grown_child.territory.map_selector.pill.tropical";
            _rowPillColors[row] = new Color(20, 140, 140);
        }
        else
        {
            pillKey = "grown_child.territory.map_selector.pill.land_only";
            _rowPillColors[row] = new Color(120, 104, 80);
        }

        _rowPillLabels[row] = I18n.Get(pillKey);
        _rowPillSizes[row] = Game1.smallFont.MeasureString(_rowPillLabels[row]);
    }

    private const string HomeIconItemId = "(O)341";      // Tea Set: a cozy, ready-to-live-in home
    private const string BuildableIconItemId = "(O)388"; // Wood: room to build
    private const string TropicalIconItemId = "(O)88";   // Coconut: island / tropical map
    private const string LandOnlyIconItemId = "(O)771";  // Fiber: land for crops only

    /// <summary>
    /// Gamepad graph for the current page: invisible rows / arrows are not navigable (myID = -500), the last
    /// visible row points down to the visible arrow, arrows point up to the last visible row, and the cursor
    /// is re-snapped if the component it was on became invisible after a page change.
    /// </summary>
    private void RefreshGamepadNavigation()
    {
        const int DisabledId = -500;
        _prevArrow.myID = _prevArrow.visible ? PrevId : DisabledId;
        _nextArrow.myID = _nextArrow.visible ? NextId : DisabledId;
        int arrowBelowId = _prevArrow.visible ? PrevId : (_nextArrow.visible ? NextId : -1);

        int lastVisibleRow = -1;
        for (int i = 0; i < RowsPerPage; i++)
        {
            if (_rows[i].visible)
            {
                _rows[i].myID = RowIdBase + i;
                _rows[i].downNeighborID = RowIdBase + i + 1;
                lastVisibleRow = i;
            }
            else
            {
                _rows[i].myID = DisabledId;
            }
        }
        if (lastVisibleRow >= 0)
            _rows[lastVisibleRow].downNeighborID = arrowBelowId;

        int arrowUpId = lastVisibleRow >= 0 ? RowIdBase + lastVisibleRow : -1;
        _prevArrow.upNeighborID = arrowUpId;
        _nextArrow.upNeighborID = arrowUpId;
        _prevArrow.rightNeighborID = _nextArrow.visible ? NextId : -1;
        _nextArrow.leftNeighborID = _prevArrow.visible ? PrevId : -1;

        if (Game1.options.SnappyMenus && currentlySnappedComponent != null && !currentlySnappedComponent.visible)
            snapToDefaultClickableComponent();
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(RowIdBase);
        snapCursorToCurrentSnappedComponent();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        RecalculateLayout();
        RefreshFittedTexts();
    }

    /// <summary>
    /// v9.0.0 Crisp typography: resolves every row text at 1.0 for the current layout (pill shown only if it leaves
    /// the name >= 40 % of the row; name / warning truncated cleanly with "..."). Runs on page / layout change only.
    /// </summary>
    private void RefreshFittedTexts()
    {
        float maxTextW = width - 96f;
        _titleFit = FitText(_title, Game1.dialogueFont, maxTextW);
        _subtitleFit = FitText(_subtitle, Game1.smallFont, maxTextW);
        _pageTextFit = FitText(_pageText, Game1.smallFont, maxTextW);

        for (int i = 0; i < RowsPerPage; i++)
        {
            Rectangle r = _rows[i].bounds;
            int iconSize = Math.Min(RowIconSize, r.Height - 12);
            Vector2 pillSz = _rowPillSizes[i];
            int pillW = pillSz.X > 0f ? (int)Math.Ceiling(pillSz.X) + 20 : 0;
            float textX = r.X + 14 + iconSize + 12;
            float fullTextW = r.Right - 14 - textX;
            _rowShowPill[i] = pillW > 0 && fullTextW - pillW - 12 >= fullTextW * 0.40f;
            float textMaxW = Math.Max(40f, fullTextW - (_rowShowPill[i] ? pillW + 12 : 0));
            _rowLabelsFit[i] = FitText(_rowLabels[i], Game1.smallFont, textMaxW);
            // The warning line runs underneath, so it may use the full row width up to the pill
            _rowWarningsFit[i] = FitText(_rowWarnings[i], Game1.smallFont, textMaxW);
        }
    }

    private static string FitText(string text, SpriteFont font, float maxW)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        if (font.MeasureString(text).X <= maxW)
            return text;
        return CompanionUiTheme.TruncateWithEllipsis(font, text, maxW);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_dispatched)
            return;

        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
        {
            Game1.playSound("bigDeSelect");
            exitThisMenu(playSound: false);
            return;
        }

        if (_prevArrow.visible && _prevArrow.containsPoint(x, y))
        {
            _page--;
            Game1.playSound("smallSelect");
            RefreshPage();
            return;
        }

        if (_nextArrow.visible && _nextArrow.containsPoint(x, y))
        {
            _page++;
            Game1.playSound("smallSelect");
            RefreshPage();
            return;
        }

        for (int i = 0; i < RowsPerPage; i++)
        {
            if (!_rows[i].visible || !_rows[i].containsPoint(x, y))
                continue;
            int idx = _page * RowsPerPage + i;
            if (idx >= _maps.Count)
                return;
            if (_rowNeedsConfirm[i] && !string.IsNullOrWhiteSpace(_rowWarnings[i]))
            {
                ConfirmRiskyMapThenOpen(_maps[idx], _rowWarnings[i]);
                return;
            }
            OpenAerialCameraOn(_maps[idx].LocationName);
            return;
        }
    }

    /// <summary>v9.1.1 (Q06) True when a Fisher could neither fish on the map nor walk to the valley's waters.</summary>
    private static bool IsIsolatedWithoutFishableWater(string locationName)
    {
        return GrownChildFisherService.IsIsolatedWithoutFishableWater(Game1.getLocationFromName(locationName));
    }

    /// <summary>
    /// v9.1.1 (Q01/Q06): short confirmation before opening the aerial camera on a map that does not allow
    /// buildings (or an isolated map without water for a Fisher), so the consequence is never discovered later.
    /// </summary>
    private void ConfirmRiskyMapThenOpen(TerritoryLocationCandidate map, string warning)
    {
        _dispatched = true;
        Game1.playSound("smallSelect");
        string cid = _childNpcId;
        var ownerRef = _owner;
        string locationName = map.LocationName;
        string question = I18n.Get("grown_child.territory.confirm_pick_question", new { map = map.DisplayLabel, warning });
        exitThisMenuNoSound();
        GrownChildMenuLauncher.Enqueue(
            tag: $"ExpansionMapConfirm:{cid}",
            owner: ownerRef,
            openAction: () =>
            {
                if (!Context.IsWorldReady || Game1.currentLocation == null)
                    return;
                var responses = new[]
                {
                    new Response("pick_yes", I18n.Get("grown_child.territory.confirm_pick_yes")),
                    new Response("pick_no", I18n.Get("grown_child.territory.confirm_pick_no"))
                };
                ValleyBuddies.Execution.NpcActionExecutor.MarkVbDialogueOpened();
                Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
                {
                    if (!string.Equals(answer, "pick_yes", StringComparison.OrdinalIgnoreCase))
                        return;
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"ExpansionMapPick:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null)
                                return;
                            if (Game1.getLocationFromName(locationName) == null)
                            {
                                ModEntry.ModMonitor?.Log($"[GrownChildren][Territory] Expansion map '{locationName}' is no longer loaded.", LogLevel.Debug);
                                return;
                            }
                            Game1.activeClickableMenu = new GrownChildFarmZoneMenu(ownerRef, liveProf, isTerritoryBoundsMode: true, targetLocationName: locationName);
                            Game1.playSound("shwip");
                        });
                });
            });
    }

    private void OpenAerialCameraOn(string locationName)
    {
        _dispatched = true;
        // v9.0 Picking a map is a clean "smallSelect"; the aerial camera opening itself whooshes in with "shwip"
        Game1.playSound("smallSelect");
        string cid = _childNpcId;
        var ownerRef = _owner;
        exitThisMenuNoSound();
        GrownChildMenuLauncher.Enqueue(
            tag: $"ExpansionMapPick:{cid}",
            owner: ownerRef,
            openAction: () =>
            {
                if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null)
                    return;
                if (Game1.getLocationFromName(locationName) == null)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Territory] Expansion map '{locationName}' is no longer loaded.", LogLevel.Debug);
                    return;
                }
                Game1.activeClickableMenu = new GrownChildFarmZoneMenu(ownerRef, liveProf, isTerritoryBoundsMode: true, targetLocationName: locationName);
                Game1.playSound("shwip");
            });
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_dispatched)
            return;
        if (Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            Game1.playSound("bigDeSelect");
            exitThisMenu(playSound: false);
            return;
        }
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        base.receiveGamePadButton(b);
        if (b == Buttons.LeftShoulder && _prevArrow.visible)
        {
            _page--;
            Game1.playSound("smallSelect");
            RefreshPage();
        }
        else if (b == Buttons.RightShoulder && _nextArrow.visible)
        {
            _page++;
            Game1.playSound("smallSelect");
            RefreshPage();
        }
    }

    public override void draw(SpriteBatch b)
    {
        if (!Game1.options.showMenuBackground)
            b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.55f);

        Game1.drawDialogueBox(xPositionOnScreen, yPositionOnScreen - 96, width, height + 96, speaker: false, drawOnlyBox: true);

        DrawCentered(b, _titleFit, Game1.dialogueFont, yPositionOnScreen + 16, Game1.textColor);
        DrawCentered(b, _subtitleFit, Game1.smallFont, yPositionOnScreen + 76, Game1.textShadowColor);

        int mx = Game1.getMouseX(ui_scale: true);
        int my = Game1.getMouseY(ui_scale: true);
        for (int i = 0; i < RowsPerPage; i++)
        {
            if (!_rows[i].visible)
                continue;
            Rectangle r = _rows[i].bounds;
            bool hover = r.Contains(mx, my);
            Color tint = _rowIsCurrent[i] ? new Color(255, 236, 190) : (hover ? Color.Wheat : Color.White);
            drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), r.X, r.Y, r.Width, r.Height, tint, 4f, drawShadow: false);
            string label = _rowLabelsFit[i];
            string warning = _rowWarningsFit[i];
            int lineH = Game1.smallFont.LineSpacing;

            // v9.0 Left: native map-kind icon. Right: colored status pill (all cached in RefreshPage)
            int iconSize = Math.Min(RowIconSize, r.Height - 12);
            _rowIcons[i].DrawFitted(b, new Rectangle(r.X + 14, r.Y + (r.Height - iconSize) / 2, iconSize, iconSize), Color.White);
            if (_rowShowPill[i])
            {
                // v9.0.0 Crisp typography: pill label at 1.0, whole-pixel position
                Vector2 pillSz = _rowPillSizes[i];
                int pillW = (int)Math.Ceiling(pillSz.X) + 20;
                int pillH = lineH + 8;
                Rectangle pill = new(r.Right - 14 - pillW, r.Y + (r.Height - pillH) / 2, pillW, pillH);
                b.Draw(Game1.staminaRect, pill, _rowPillColors[i]);
                GrownChildUiText.Draw(b, _rowPillLabels[i], Game1.smallFont,
                    new Vector2(pill.X + 10, pill.Y + 4), Color.White, 1.0f);
            }

            int textX = r.X + 14 + iconSize + 12;
            if (string.IsNullOrEmpty(warning))
            {
                GrownChildUiText.Draw(b, label, Game1.smallFont,
                    new Vector2(textX, r.Y + (r.Height - lineH) / 2), Game1.textColor, 1.0f);
            }
            else
            {
                // Two 1.0 lines inside the 64 px row: map name on top, dark-red "no buildings" warning underneath
                int topY = r.Y + Math.Max(4, (r.Height - lineH * 2) / 2);
                GrownChildUiText.Draw(b, label, Game1.smallFont,
                    new Vector2(textX, topY), Game1.textColor, 1.0f);
                GrownChildUiText.Draw(b, warning, Game1.smallFont,
                    new Vector2(textX, topY + lineH), new Color(140, 29, 29), 1.0f);
            }
        }

        if (_prevArrow.visible)
            _prevArrow.draw(b);
        if (_nextArrow.visible)
            _nextArrow.draw(b);
        DrawCentered(b, _pageTextFit, Game1.smallFont, yPositionOnScreen + height - 64, Game1.textColor);

        base.draw(b);
        drawMouse(b);
    }

    /// <summary>v9.0.0 Draws a pre-fitted (cached) string centered at 1.0 on whole pixels.</summary>
    private void DrawCentered(SpriteBatch b, string text, SpriteFont font, int y, Color color)
    {
        if (string.IsNullOrEmpty(text))
            return;
        float w = font.MeasureString(text).X;
        int x = xPositionOnScreen + (int)Math.Round((width - w) / 2f);
        GrownChildUiText.Draw(b, text, font, new Vector2(x, y), color, 1.0f);
    }
}
