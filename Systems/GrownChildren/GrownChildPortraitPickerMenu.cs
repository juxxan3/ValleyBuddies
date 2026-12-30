using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Native Stardew-style visual gallery menu for selecting a grown child's portrait (curated bank,
/// community custom_portraits/*.png auto-reloaded on open, or automatic sprite-bust fallback).
/// Crisp Game1.smallFont 1.0f typography, >=52px buttons, native Game1.mouseCursors pagination arrows,
/// paginates 8 cards per page and strictly disposes all temporary GPU textures on page change and exit.
/// </summary>
public sealed class GrownChildPortraitPickerMenu : IClickableMenu
{
    private const int GridCols = 4;
    private const int GridRows = 2;
    private const int CardsPerPage = GridCols * GridRows;

    private static readonly Rectangle LeftArrowSrc = new(352, 495, 12, 11);
    private static readonly Rectangle RightArrowSrc = new(365, 495, 12, 11);

    private readonly GrownChildProfile _draftProfile;
    private readonly Farmer _owner;
    private readonly Action<string> _onPortraitChosen;
    private readonly Action _onCancel;
    private readonly Action? _onEmergencyClose;

    private string _activeFilter = "All"; // All | Female | Male | Neutral | Custom
    private bool _suggestSimilar = false;
    private int _currentPage = 0;
    private string _selectedPortraitId;
    private int _selectedExpressionIndex = 0; // 0..5 -> $0, $h, $s, $u, $l, $a

    private List<ChildPortraitEntry?> _filteredItems = new(); // null represents "Auto (from sprite)"
    private readonly List<(string PortraitId, Texture2D Texture)> _pageTextures = new();
    private Texture2D? _selectedBigTexture;
    private bool _exitCallbackHandled;

    /// <summary>
    /// Nobody has added portraits: the only one is made from the child's sprite, with one face for every mood. There is
    /// nothing to filter, turn pages through or suggest, so the menu becomes a card of the child.
    /// </summary>
    private bool _onlyAuto;

    // Layout rectangles (recalculated responsively on open and window resize)
    private readonly List<(string FilterKey, Rectangle Bounds)> _filterButtons = new();
    private Rectangle _suggestButtonBounds;
    private readonly List<Rectangle> _cardBounds = new();
    private Rectangle _prevPageBounds;
    private Rectangle _nextPageBounds;
    private Rectangle _rightPanelBounds;
    private Rectangle _bigPortraitBoxBounds;
    private readonly List<(int ExprIdx, Rectangle Bounds)> _expressionButtons = new();
    private Rectangle _confirmButtonBounds;
    private Rectangle _backButtonBounds;

    // the faces that this child can have: first the one that goes with their looks, and then all the drawn ones
    private readonly List<string> _faces = new();
    private Rectangle _previousFaceBounds;
    private Rectangle _nextFaceBounds;

    public GrownChildPortraitPickerMenu(
        Farmer owner,
        GrownChildProfile draftProfile,
        Action<string> onPortraitChosen,
        Action onCancel,
        Action? onEmergencyClose = null)
    {
        _owner = owner ?? Game1.player;
        _draftProfile = draftProfile?.Clone() ?? new GrownChildProfile();
        _onPortraitChosen = onPortraitChosen;
        _onCancel = onCancel;
        _onEmergencyClose = onEmergencyClose;
        _selectedPortraitId = _draftProfile.Appearance.PortraitId ?? string.Empty;

        // Live reload so community PNGs dropped into custom_portraits/ appear immediately without restart
        GrownChildPortraitBankService.Instance.ReloadCatalog();
        _onlyAuto = GrownChildPortraitBankService.Instance.GetAllEntries().Count == 0;
        _faces.Add(string.Empty);
        _faces.AddRange(DrawnPortrait.HeadsFor(_draftProfile.Appearance.IsMale));
        if (_onlyAuto && !_faces.Contains(_selectedPortraitId))
            _selectedPortraitId = string.Empty;

        RecalculateLayout();
        RebuildFilteredList();
        RebuildPageTextures();
        RebuildSelectedBigTexture();
    }

    private void RecalculateLayout()
    {
        int maxW = Math.Max(320, Game1.uiViewport.Width - 16);
        int maxH = Math.Max(320, Game1.uiViewport.Height - 16);
        if (_onlyAuto)
        {
            LayoutCard(Math.Min(CardWidth, maxW), Math.Min(CardHeight, maxH));
            return;
        }

        width = Math.Min(1040, Math.Min(maxW, Math.Max(740, Game1.uiViewport.Width - 48)));
        height = Math.Min(680, Math.Min(maxH, Math.Max(560, Game1.uiViewport.Height - 40)));
        xPositionOnScreen = Math.Max(8, (Game1.uiViewport.Width - width) / 2);
        yPositionOnScreen = Math.Max(8, (Game1.uiViewport.Height - height) / 2);

        initializeUpperRightCloseButton();

        int pad = width < 820 ? 18 : 26;
        int topBarY = yPositionOnScreen + 76;
        int availBarW = width - pad * 2;

        // Filter bar + Suggest Similar toggle (52px crisp buttons; wraps cleanly if localized labels exceed width)
        _filterButtons.Clear();
        string[] filters = { "All", "Female", "Male", "Neutral", "Custom" };
        int btnH = 52;
        string suggestLbl = I18n.Get("grown_child.portraits.suggest_similar");
        int suggestW = Math.Min(availBarW, Math.Max(180, (int)Game1.smallFont.MeasureString(suggestLbl).X + 38));

        int totalFilterW = 0;
        var rawFilterWidths = new List<int>(filters.Length);
        foreach (string fk in filters)
        {
            string lbl = GetFilterLabel(fk);
            int bw = Math.Max(82, (int)Game1.smallFont.MeasureString(lbl).X + 30);
            rawFilterWidths.Add(bw);
            totalFilterW += bw + 6;
        }

        bool wrapSuggestRow = (totalFilterW + suggestW + 4) > availBarW;
        if (totalFilterW > availBarW)
        {
            int gapTotal = (filters.Length - 1) * 6;
            int fitEach = Math.Max(68, (availBarW - gapTotal) / filters.Length);
            for (int i = 0; i < rawFilterWidths.Count; i++)
                rawFilterWidths[i] = fitEach;
        }

        int fx = xPositionOnScreen + pad;
        for (int i = 0; i < filters.Length; i++)
        {
            int bw = rawFilterWidths[i];
            _filterButtons.Add((filters[i], new Rectangle(fx, topBarY, bw, btnH)));
            fx += bw + 6;
        }

        int contentY;
        if (wrapSuggestRow)
        {
            int sugY = topBarY + btnH + 6;
            _suggestButtonBounds = new Rectangle(xPositionOnScreen + width - pad - suggestW, sugY, suggestW, 48);
            contentY = sugY + 48 + 10;
        }
        else
        {
            int suggestX = xPositionOnScreen + width - pad - suggestW;
            _suggestButtonBounds = new Rectangle(suggestX, topBarY, suggestW, btnH);
            contentY = topBarY + btnH + 12;
        }

        // Split: Left 4x2 grid, Right Stardew Dialogue Viewer (capped cleanly above bottom bar on 480p/Android)
        int bottomY = yPositionOnScreen + height - 62;
        int contentH = Math.Max(140, bottomY - contentY - 8);

        int rightW = Math.Clamp((int)(width * 0.35f), 270, 356);
        int leftW = Math.Max(260, width - (pad * 3) - rightW);
        int leftX = xPositionOnScreen + pad;
        int rightX = leftX + leftW + pad;

        _rightPanelBounds = new Rectangle(rightX, contentY, rightW, contentH);

        // 4x2 cards strictly bounded inside leftW & contentH
        _cardBounds.Clear();
        int cardGap = contentH < 260 ? 6 : 10;
        int pagerH = 40;
        int gridH = Math.Max(100, contentH - pagerH - 8);
        int cardW = Math.Max(64, (leftW - cardGap * (GridCols - 1)) / GridCols);
        int cardH = Math.Max(48, (gridH - cardGap * (GridRows - 1)) / GridRows);

        for (int r = 0; r < GridRows; r++)
        {
            for (int c = 0; c < GridCols; c++)
            {
                _cardBounds.Add(new Rectangle(
                    leftX + c * (cardW + cardGap),
                    contentY + r * (cardH + cardGap),
                    cardW,
                    cardH));
            }
        }

        // Native Game1.mouseCursors pagination arrows flanking the page counter
        int pagerY = Math.Min(contentY + contentH - pagerH, contentY + GridRows * cardH + cardGap + 4);
        int pagerCenterX = leftX + leftW / 2;
        _prevPageBounds = new Rectangle(pagerCenterX - 116, pagerY + 2, 44, 40);
        _nextPageBounds = new Rectangle(pagerCenterX + 72, pagerY + 2, 44, 40);

        // Right viewer: portrait preview + 6 expression buttons (3x2) + sample line
        int bigBoxSize = contentH < 280 ? 84 : (contentH < 370 ? 112 : 144);
        _bigPortraitBoxBounds = new Rectangle(
            _rightPanelBounds.X + (_rightPanelBounds.Width - bigBoxSize) / 2,
            _rightPanelBounds.Y + 10,
            bigBoxSize,
            bigBoxSize);

        _expressionButtons.Clear();
        int exprStartY = _bigPortraitBoxBounds.Bottom + 8;
        int exprGap = 6;
        int exprW = (_rightPanelBounds.Width - 24 - exprGap * 2) / 3;
        int exprH = contentH < 280 ? 34 : (contentH < 370 ? 44 : 48);
        for (int i = 0; i < 6; i++)
        {
            int er = i / 3;
            int ec = i % 3;
            _expressionButtons.Add((i, new Rectangle(
                _rightPanelBounds.X + 12 + ec * (exprW + exprGap),
                exprStartY + er * (exprH + exprGap),
                exprW,
                exprH)));
        }

        LayoutBottomBar(pad, bottomY);
        BuildGamepadComponents();
    }

    // Bottom bar (52px crisp buttons dynamically sized for ES/DE/FR labels)
    private void LayoutBottomBar(int pad, int bottomY)
    {
        int actionW = Math.Clamp((int)Game1.smallFont.MeasureString(I18n.Get("grown_child.portraits.choose")).X + 44, 186, 290);
        int backW = Math.Clamp((int)Game1.smallFont.MeasureString(I18n.Get("grown_child.portraits.back")).X + 44, 124, 190);
        _confirmButtonBounds = new Rectangle(xPositionOnScreen + width - pad - actionW, bottomY, actionW, 52);
        _backButtonBounds = new Rectangle(_confirmButtonBounds.X - backW - 14, bottomY, backW, 52);
    }

    // ── The card of the child, while there is only one portrait ──
    private const int CardWidth = 940;          // the folder name in the advice is one long word
    private const int CardHeight = 520;
    private const int CardPad = 32;

    private void LayoutCard(int wide, int high)
    {
        width = wide;
        height = high;
        xPositionOnScreen = Math.Max(8, (Game1.uiViewport.Width - width) / 2);
        yPositionOnScreen = Math.Max(8, (Game1.uiViewport.Height - height) / 2);
        initializeUpperRightCloseButton();

        _filterButtons.Clear();
        _cardBounds.Clear();
        _expressionButtons.Clear();
        _suggestButtonBounds = _prevPageBounds = _nextPageBounds = Rectangle.Empty;

        int top = yPositionOnScreen + 84;
        int bottomY = yPositionOnScreen + height - 76;
        // The portrait is 64 pixels: it is shown at a whole multiple, inside a 16-pixel frame
        int scale = Math.Clamp((bottomY - top - 56) / 64, 1, 4);
        int box = scale * 64 + 32;
        _bigPortraitBoxBounds = new Rectangle(xPositionOnScreen + CardPad, top, box, box);
        _previousFaceBounds = new Rectangle(_bigPortraitBoxBounds.X, _bigPortraitBoxBounds.Bottom + 6, 48, 44);
        _nextFaceBounds = new Rectangle(_bigPortraitBoxBounds.Right - 48, _previousFaceBounds.Y, 48, 44);
        int panelX = _bigPortraitBoxBounds.Right + 16;
        _rightPanelBounds = new Rectangle(panelX, top, xPositionOnScreen + width - CardPad - panelX, bottomY - top - 16);

        LayoutBottomBar(CardPad, bottomY);
        BuildGamepadComponents();
    }

    private void DrawCard(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), _rightPanelBounds.X, _rightPanelBounds.Y,
            _rightPanelBounds.Width, _rightPanelBounds.Height, new Color(245, 228, 198), 1f, drawShadow: false);
        bool hovered = _bigPortraitBoxBounds.Contains(mx, my);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), _bigPortraitBoxBounds.X, _bigPortraitBoxBounds.Y,
            _bigPortraitBoxBounds.Width, _bigPortraitBoxBounds.Height, hovered ? new Color(255, 232, 162) : Color.White, 1f, drawShadow: false);
        if (_selectedBigTexture is { IsDisposed: false })
        {
            Rectangle face = _bigPortraitBoxBounds;
            face.Inflate(-16, -16);
            b.Draw(_selectedBigTexture, face, new Rectangle(0, 0, 64, 64), Color.White);
        }

        // Under the portrait, the arrows that change the face and which one it is
        DrawNativeArrow(b, _previousFaceBounds, isRight: false, enabled: true, mx, my);
        DrawNativeArrow(b, _nextFaceBounds, isRight: true, enabled: true, mx, my);
        string which = FaceCaption(_selectedPortraitId);
        Vector2 size = Game1.smallFont.MeasureString(which);
        float scale = Math.Min(1f, (_nextFaceBounds.X - _previousFaceBounds.Right - 8) / Math.Max(1f, size.X));
        GrownChildUiText.Draw(b, which, Game1.smallFont,
            new Vector2(_bigPortraitBoxBounds.Center.X - size.X * scale / 2f, _previousFaceBounds.Center.Y - size.Y * scale / 2f + 2), Game1.textColor, scale);

        // What the child says, and how to bring portraits of your own
        int textWidth = _rightPanelBounds.Width - 48;
        string line = Game1.parseText(SampleLine(), Game1.dialogueFont, textWidth);
        GrownChildUiText.Draw(b, line, Game1.dialogueFont, new Vector2(_rightPanelBounds.X + 24, _rightPanelBounds.Y + 22), Game1.textColor);
        string hint = Game1.parseText(I18n.Get("grown_child.portraits.empty_hint"), Game1.smallFont, textWidth);
        GrownChildUiText.Draw(b, hint, Game1.smallFont,
            new Vector2(_rightPanelBounds.X + 24, _rightPanelBounds.Bottom - Game1.smallFont.MeasureString(hint).Y - 18), Game1.textColor * 0.8f);
    }

    private string FaceCaption(string portraitId)
    {
        int at = _faces.IndexOf(portraitId);
        return at <= 0 ? I18n.Get("grown_child.portraits.auto_label") : $"{at} / {_faces.Count - 1}";
    }

    private void ChangeFace(int step)
    {
        int at = Math.Max(0, _faces.IndexOf(_selectedPortraitId));
        _selectedPortraitId = _faces[(at + step + _faces.Count) % _faces.Count];
        Game1.playSound("shwip");
        RebuildSelectedBigTexture();
    }

    private string ChildName()
    {
        return string.IsNullOrWhiteSpace(_draftProfile.DisplayName) ? I18n.Get("grown_child.creator.default_name") : _draftProfile.DisplayName;
    }

    /// <summary>A line of family talk for the mood on show.</summary>
    private string SampleLine()
    {
        return I18n.Get($"grown_child.portraits.sample_expr.{_selectedExpressionIndex}", new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(_draftProfile, _owner),
            childName = ChildName()
        });
    }

    private void BuildGamepadComponents()
    {
        string? prevSnapName = currentlySnappedComponent?.name;
        allClickableComponents = new List<ClickableComponent>();
        int cid = 4000;
        void AddComp(Rectangle r, string name)
        {
            allClickableComponents.Add(new ClickableComponent(r, name)
            {
                myID = cid++,
                upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                rightNeighborID = ClickableComponent.SNAP_AUTOMATIC
            });
        }

        if (_onlyAuto)
        {
            AddComp(_bigPortraitBoxBounds, "face");
            AddComp(_previousFaceBounds, "face_previous");
            AddComp(_nextFaceBounds, "face_next");
        }
        else
        {
            foreach (var (_, rect) in _filterButtons)
                AddComp(rect, $"filter_{cid}");
            AddComp(_suggestButtonBounds, "suggest");
            for (int i = 0; i < _cardBounds.Count; i++)
                AddComp(_cardBounds[i], $"card_{i}");
            AddComp(_prevPageBounds, "prev");
            AddComp(_nextPageBounds, "next");
            foreach (var (idx, rect) in _expressionButtons)
                AddComp(rect, $"expr_{idx}");
        }
        AddComp(_backButtonBounds, "back");
        AddComp(_confirmButtonBounds, "confirm");
        if (upperRightCloseButton != null)
            allClickableComponents.Add(upperRightCloseButton);

        if (Game1.options.SnappyMenus && allClickableComponents.Count > 0)
        {
            var matched = !string.IsNullOrEmpty(prevSnapName)
                ? allClickableComponents.FirstOrDefault(c => string.Equals(c.name, prevSnapName, StringComparison.Ordinal))
                : null;
            if (matched != null)
            {
                currentlySnappedComponent = matched;
            }
            else if (currentlySnappedComponent == null || !allClickableComponents.Contains(currentlySnappedComponent))
            {
                currentlySnappedComponent = allClickableComponents[0];
                snapCursorToCurrentSnappedComponent();
            }
        }
    }

    private void RebuildFilteredList()
    {
        var bank = GrownChildPortraitBankService.Instance;
        IEnumerable<ChildPortraitEntry> source = _suggestSimilar
            ? bank.RankPortraitsForAppearance(_draftProfile.Appearance, _draftProfile.PersonalityArchetype)
            : bank.GetAllEntries();

        source = _activeFilter switch
        {
            "Female" => source.Where(e => string.Equals(e.Gender, "Female", StringComparison.OrdinalIgnoreCase)),
            "Male" => source.Where(e => string.Equals(e.Gender, "Male", StringComparison.OrdinalIgnoreCase)),
            "Neutral" => source.Where(e => string.Equals(e.Gender, "Neutral", StringComparison.OrdinalIgnoreCase)),
            "Custom" => source.Where(e => e.IsCustomUserFile),
            _ => source
        };

        _filteredItems = new List<ChildPortraitEntry?> { null }; // Card 0 is always "Auto (from sprite)"
        string own = _draftProfile.Appearance.IsMale ? "Male" : "Female";
        if (_activeFilter == "All" || _activeFilter == own)
            _filteredItems.AddRange(_faces.Skip(1).Select(id => new ChildPortraitEntry { Id = id, Gender = own }));
        _filteredItems.AddRange(source);

        int maxPage = Math.Max(0, (_filteredItems.Count - 1) / CardsPerPage);
        _currentPage = Math.Clamp(_currentPage, 0, maxPage);
    }

    private void DisposePageTextures()
    {
        foreach (var (_, tex) in _pageTextures)
        {
            try { tex?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("PortraitPicker", swallowedEx); }
        }
        _pageTextures.Clear();
    }

    private void DisposeSelectedBigTexture()
    {
        try { _selectedBigTexture?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("PortraitPicker", swallowedEx); }
        _selectedBigTexture = null;
    }

    private void RebuildPageTextures()
    {
        DisposePageTextures();

        int start = _currentPage * CardsPerPage;
        int end = Math.Min(_filteredItems.Count, start + CardsPerPage);

        for (int i = start; i < end; i++)
        {
            ChildPortraitEntry? entry = _filteredItems[i];
            string pid = entry?.Id ?? string.Empty;

            var tempProfile = _draftProfile.Clone();
            tempProfile.Appearance.PortraitId = pid;
            var tex = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(tempProfile);
            _pageTextures.Add((pid, tex));
        }
    }

    private void RebuildSelectedBigTexture()
    {
        DisposeSelectedBigTexture();
        var tempProfile = _draftProfile.Clone();
        tempProfile.Appearance.PortraitId = _selectedPortraitId;
        _selectedBigTexture = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(tempProfile);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        RecalculateLayout();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            Game1.playSound("bigDeSelect");
            CloseAndInvoke(_onCancel);
            return;
        }
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.B || b == Buttons.Start)
        {
            Game1.playSound("bigDeSelect");
            CloseAndInvoke(_onCancel);
            return;
        }
        base.receiveGamePadButton(b);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
        {
            Game1.playSound("bigDeSelect");
            CloseAndInvoke(_onCancel);
            return;
        }

        if (_onlyAuto && (_previousFaceBounds.Contains(x, y) || _nextFaceBounds.Contains(x, y)))
        {
            ChangeFace(_nextFaceBounds.Contains(x, y) ? 1 : -1);
            return;
        }

        // The card: poke the child and they say something else
        if (_onlyAuto && _bigPortraitBoxBounds.Contains(x, y))
        {
            _selectedExpressionIndex = (_selectedExpressionIndex + 1) % 6;
            Game1.playSound("smallSelect");
            return;
        }

        // Filter tabs
        foreach (var (fk, rect) in _filterButtons)
        {
            if (rect.Contains(x, y))
            {
                if (!string.Equals(_activeFilter, fk, StringComparison.OrdinalIgnoreCase))
                {
                    _activeFilter = fk;
                    _currentPage = 0;
                    Game1.playSound("smallSelect");
                    RebuildFilteredList();
                    RebuildPageTextures();
                }
                return;
            }
        }

        // Suggest similar toggle
        if (_suggestButtonBounds.Contains(x, y))
        {
            _suggestSimilar = !_suggestSimilar;
            _currentPage = 0;
            Game1.playSound("smallSelect");
            RebuildFilteredList();
            RebuildPageTextures();
            return;
        }

        // Portrait cards on current page
        for (int i = 0; i < _pageTextures.Count && i < _cardBounds.Count; i++)
        {
            if (_cardBounds[i].Contains(x, y))
            {
                string pickedId = _pageTextures[i].PortraitId;
                if (!string.Equals(_selectedPortraitId, pickedId, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedPortraitId = pickedId;
                    RebuildSelectedBigTexture();
                }
                Game1.playSound("smallSelect");
                return;
            }
        }

        // Pager
        int totalPages = Math.Max(1, (_filteredItems.Count + CardsPerPage - 1) / CardsPerPage);
        if (_prevPageBounds.Contains(x, y) && _currentPage > 0)
        {
            _currentPage--;
            Game1.playSound("shwip");
            RebuildPageTextures();
            return;
        }
        if (_nextPageBounds.Contains(x, y) && _currentPage < totalPages - 1)
        {
            _currentPage++;
            Game1.playSound("shwip");
            RebuildPageTextures();
            return;
        }

        // 6 expressions
        foreach (var (exprIdx, rect) in _expressionButtons)
        {
            if (rect.Contains(x, y))
            {
                _selectedExpressionIndex = exprIdx;
                Game1.playSound("smallSelect");
                return;
            }
        }

        // Confirm / Back
        if (_confirmButtonBounds.Contains(x, y))
        {
            Game1.playSound("coin");
            string finalId = _selectedPortraitId;
            CloseAndInvoke(() => _onPortraitChosen(finalId));
            return;
        }

        if (_backButtonBounds.Contains(x, y))
        {
            Game1.playSound("bigDeSelect");
            CloseAndInvoke(_onCancel);
            return;
        }
    }

    private void CloseAndInvoke(Action callback)
    {
        if (_exitCallbackHandled)
            return;
        _exitCallbackHandled = true;
        DisposePageTextures();
        DisposeSelectedBigTexture();
        exitThisMenuNoSound();
        callback?.Invoke();
    }

    protected override void cleanupBeforeExit()
    {
        DisposePageTextures();
        DisposeSelectedBigTexture();
        if (!_exitCallbackHandled)
        {
            _exitCallbackHandled = true;
            _onEmergencyClose?.Invoke();
        }
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        DisposePageTextures();
        DisposeSelectedBigTexture();
        if (!_exitCallbackHandled)
        {
            _exitCallbackHandled = true;
            _onEmergencyClose?.Invoke();
        }
        base.emergencyShutDown();
    }

    public override void draw(SpriteBatch b)
    {
        int mx = Game1.getMouseX(true);
        int my = Game1.getMouseY(true);

        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.65f);

        // Main Stardew parchment frame
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, width, height, Color.White);

        // Crisp title
        string title = I18n.Get("grown_child.portraits.title");
        SpriteFont titleFont = Game1.dialogueFont.MeasureString(title).X <= width - 120 ? Game1.dialogueFont : Game1.smallFont;
        Vector2 titleSize = titleFont.MeasureString(title);
        GrownChildUiText.Draw(b, title, titleFont,
            new Vector2(xPositionOnScreen + (width - titleSize.X) / 2f, yPositionOnScreen + 24),
            Game1.textColor);

        if (_onlyAuto)
        {
            DrawCard(b, mx, my);
            DrawBottomBar(b, mx, my);
            return;
        }

        // Filter bar
        foreach (var (fk, rect) in _filterButtons)
        {
            bool active = string.Equals(_activeFilter, fk, StringComparison.OrdinalIgnoreCase);
            DrawNativeButton(b, rect, GetFilterLabel(fk), active ? new Color(255, 224, 150) : Color.White, active, mx, my);
        }

        DrawNativeButton(b, _suggestButtonBounds, I18n.Get("grown_child.portraits.suggest_similar"),
            _suggestSimilar ? new Color(190, 238, 175) : Color.White, _suggestSimilar, mx, my);

        // Left Grid Cards
        int startIdx = _currentPage * CardsPerPage;
        for (int i = 0; i < _pageTextures.Count && i < _cardBounds.Count; i++)
        {
            Rectangle card = _cardBounds[i];
            var (pid, tex) = _pageTextures[i];
            bool isSelected = string.Equals(_selectedPortraitId, pid, StringComparison.OrdinalIgnoreCase);

            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                card.X, card.Y, card.Width, card.Height,
                isSelected ? new Color(255, 232, 162) : new Color(248, 236, 212), 1f, drawShadow: false);

            // the empty edge of the picture stays out, so that it fits at twice its size
            int pSize = 60 * Math.Max(1, Math.Min((card.Width - 20) / 60, (card.Height - 64) / 60));
            Rectangle dst = new Rectangle(card.X + (card.Width - pSize) / 2, card.Y + 12, pSize, pSize);
            if (tex != null && !tex.IsDisposed)
            {
                b.Draw(tex, dst, new Rectangle(2, 2, 60, 60), Color.White);
            }

            ChildPortraitEntry? meta = (startIdx + i < _filteredItems.Count) ? _filteredItems[startIdx + i] : null;
            string caption = meta == null
                ? I18n.Get("grown_child.portraits.auto_label")
                : (meta.IsCustomUserFile && meta.Id.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)
                    ? meta.Id.Substring(7)
                    : DrawnPortrait.IsHead(meta.Id) ? FaceCaption(meta.Id) : meta.Id);
            if (meta == null)
                caption = Game1.parseText(caption, Game1.smallFont, card.Width - 20);
            else if (caption.Length > 12)
                caption = caption.Substring(0, 10) + "..";
            Vector2 cSize = Game1.smallFont.MeasureString(caption);
            float cScale = cSize.X > card.Width - 16 ? Math.Clamp((card.Width - 16f) / cSize.X, 0.85f, 1.0f) : 1.0f;
            GrownChildUiText.Draw(b, caption, Game1.smallFont,
                new Vector2(card.X + (card.Width - cSize.X * cScale) / 2f, card.Bottom - cSize.Y * cScale - 8),
                Game1.textColor, cScale);
        }

        // Native pagination arrows + page counter, when there is more than one page
        int totalPages = Math.Max(1, (_filteredItems.Count + CardsPerPage - 1) / CardsPerPage);
        if (totalPages > 1)
        {
            DrawNativeArrow(b, _prevPageBounds, isRight: false, enabled: _currentPage > 0, mx, my);
            DrawNativeArrow(b, _nextPageBounds, isRight: true, enabled: _currentPage < totalPages - 1, mx, my);

            string pageText = I18n.Get("grown_child.portraits.page_counter", new { page = _currentPage + 1, total = totalPages });
            Vector2 pSizeVec = Game1.smallFont.MeasureString(pageText);
            int midPagerX = (_prevPageBounds.Right + _nextPageBounds.Left) / 2;
            GrownChildUiText.Draw(b, pageText, Game1.smallFont,
                new Vector2(midPagerX - pSizeVec.X / 2f, _prevPageBounds.Y + (_prevPageBounds.Height - pSizeVec.Y) / 2f),
                Game1.textColor);
        }

        // Right Dialogue Viewer Panel
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _rightPanelBounds.X, _rightPanelBounds.Y, _rightPanelBounds.Width, _rightPanelBounds.Height,
            new Color(245, 228, 198), 1f, drawShadow: false);

        // Large expression preview
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _bigPortraitBoxBounds.X, _bigPortraitBoxBounds.Y, _bigPortraitBoxBounds.Width, _bigPortraitBoxBounds.Height,
            Color.White, 1f, drawShadow: false);

        if (_selectedBigTexture != null && !_selectedBigTexture.IsDisposed)
        {
            int cols = Math.Max(1, _selectedBigTexture.Width / 64);
            int rows = Math.Max(1, _selectedBigTexture.Height / 64);
            int safeExpr = Math.Clamp(_selectedExpressionIndex, 0, Math.Max(0, cols * rows - 1));
            Rectangle srcExpr = new Rectangle((safeExpr % cols) * 64, (safeExpr / cols) * 64, 64, 64);
            int innerSize = Math.Max(64, _bigPortraitBoxBounds.Width - 16);
            Rectangle dstExpr = new Rectangle(_bigPortraitBoxBounds.X + 8, _bigPortraitBoxBounds.Y + 8, innerSize, innerSize);
            b.Draw(_selectedBigTexture, dstExpr, srcExpr, Color.White);
        }

        // 6 Expression buttons (Game1.smallFont crisp)
        foreach (var (exprIdx, rect) in _expressionButtons)
        {
            bool sel = exprIdx == _selectedExpressionIndex;
            DrawNativeButton(b, rect, GetExpressionLabel(exprIdx), sel ? new Color(255, 224, 150) : Color.White, sel, mx, my);
        }

        // Sample family dialogue line using ParentTitle (strictly bounded inside right panel)
        string sampleRaw = SampleLine();
        int sampleY = _expressionButtons.Last().Bounds.Bottom + 10;
        int availSampleH = Math.Max(28, _rightPanelBounds.Bottom - sampleY - 10);
        string wrappedSample = Game1.parseText(sampleRaw, Game1.smallFont, Math.Max(140, _rightPanelBounds.Width - 28));
        Vector2 sampleMeasured = Game1.smallFont.MeasureString(wrappedSample);
        float sampleScale = sampleMeasured.Y > availSampleH ? Math.Clamp(availSampleH / sampleMeasured.Y, 0.85f, 1.0f) : 1.0f;
        GrownChildUiText.Draw(b, wrappedSample, Game1.smallFont, new Vector2(_rightPanelBounds.X + 14, sampleY), Game1.textColor, sampleScale);

        DrawBottomBar(b, mx, my);
    }

    private void DrawBottomBar(SpriteBatch b, int mx, int my)
    {
        DrawNativeButton(b, _backButtonBounds, I18n.Get("grown_child.portraits.back"), Color.White, false, mx, my);
        DrawNativeButton(b, _confirmButtonBounds, I18n.Get("grown_child.portraits.choose"), new Color(185, 238, 170), true, mx, my);

        upperRightCloseButton?.draw(b);
        drawMouse(b);
    }

    private static string GetFilterLabel(string key) => key switch
    {
        "Female" => I18n.Get("grown_child.portraits.filter.female"),
        "Male" => I18n.Get("grown_child.portraits.filter.male"),
        "Neutral" => I18n.Get("grown_child.portraits.filter.neutral"),
        "Custom" => I18n.Get("grown_child.portraits.filter.custom"),
        _ => I18n.Get("grown_child.portraits.filter.all")
    };

    private static string GetExpressionLabel(int idx) => idx switch
    {
        1 => I18n.Get("grown_child.portraits.expr.happy"),
        2 => I18n.Get("grown_child.portraits.expr.sad"),
        3 => I18n.Get("grown_child.portraits.expr.surprised"),
        4 => I18n.Get("grown_child.portraits.expr.family"),
        5 => I18n.Get("grown_child.portraits.expr.serious"),
        _ => I18n.Get("grown_child.portraits.expr.neutral")
    };

    private static void DrawNativeArrow(SpriteBatch b, Rectangle rect, bool isRight, bool enabled, int mx, int my)
    {
        bool hovered = enabled && rect.Contains(mx, my);
        float scale = hovered ? 3.8f : 3.5f;
        Rectangle src = isRight ? RightArrowSrc : LeftArrowSrc;
        float drawW = src.Width * scale;
        float drawH = src.Height * scale;
        Vector2 pos = new Vector2(rect.X + (rect.Width - drawW) / 2f, rect.Y + (rect.Height - drawH) / 2f);
        b.Draw(Game1.mouseCursors, pos, src, enabled ? Color.White : Color.White * 0.4f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.9f);
    }

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool boldHighlight, int mx, int my)
    {
        bool hovered = rect.Contains(mx, my);
        Color boxTint = hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint;
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);
        Vector2 sz = Game1.smallFont.MeasureString(label);
        float maxW = Math.Max(20f, rect.Width - 22f);
        float scale = sz.X > maxW ? Math.Clamp(maxW / sz.X, 0.85f, 1.0f) : 1.0f;
        Vector2 pos = new Vector2(rect.X + (rect.Width - sz.X * scale) / 2f, rect.Y + (rect.Height - sz.Y * scale) / 2f + 1f);
        GrownChildUiText.Draw(b, label, Game1.smallFont, pos, boldHighlight ? new Color(72, 34, 14) : Game1.textColor, scale);
    }
}
