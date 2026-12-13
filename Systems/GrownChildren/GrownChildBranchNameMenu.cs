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
/// v9.1.0 Clean responsive modal for naming a grown child's independent business branch and placing/refreshing
/// its vanilla Wood Signboard <c>(BC)37</c>.
/// - <c>smallFont</c> strictly at <c>1.0f</c>, 0 <c>Utility.drawTextWithShadow</c> with <c>smallFont</c>.
/// - <c>limitWidth = false</c> before setting <c>TextBox.Text</c>; releases <c>Game1.keyboardDispatcher.Subscriber</c>
///   in both <see cref="cleanupBeforeExit"/> and <see cref="emergencyShutDown"/>.
/// - 0 Harmony patches, 0 <c>RenderTarget2D</c>, PC + Gamepad + Android safe.
/// </summary>
public sealed class GrownChildBranchNameMenu : IClickableMenu
{
    private readonly Farmer _owner;
    private readonly string _childNpcId;
    private readonly string _defaultSuggestedName;
    private readonly Action? _onClosedReturn;

    private readonly TextBox _nameBox;
    private Rectangle _btnAccept;
    private Rectangle _btnDefault;
    private Rectangle _btnCancel;

    private string _titleText = string.Empty;
    private string _subtitleWrapped = string.Empty;
    private string _hintText = string.Empty;
    private string _lblAccept = string.Empty;
    private string _lblDefault = string.Empty;
    private string _lblCancel = string.Empty;
    private bool _dispatched;

    // QA Fix B (Q18/Q19): every string, size and position draw() needs is computed in RecalculateLayout() or when the
    // TextBox text changes, so draw() does 0 MeasureString / TruncateToWidth / parseText / string allocations.
    private int _titleY;
    private int _sepY;
    private int _subtitleY;
    private int _hintY;
    private string _fitHint = string.Empty;
    private string _countStr = string.Empty;
    private float _countX;
    private string? _lastSeenText;
    private readonly string[] _btnFit = new string[3];
    private readonly Vector2[] _btnTextPos = new Vector2[3];

    public GrownChildBranchNameMenu(Farmer owner, GrownChildProfile profile, Action? onClosedReturn = null)
        : base(0, 0, 620, 340, showUpperRightCloseButton: true)
    {
        _owner = owner ?? Game1.player;
        _childNpcId = profile.ChildNpcId;
        _onClosedReturn = onClosedReturn;

        var tempCopy = profile.Clone();
        tempCopy.BranchCustomName = string.Empty;
        _defaultSuggestedName = GrownChildBranchSignService.ResolveEffectiveBranchName(tempCopy);

        _nameBox = new TextBox(
            Game1.content.Load<Texture2D>("LooseSprites\\textBox"),
            null,
            Game1.smallFont,
            Game1.textColor);
        _nameBox.limitWidth = false;
        _nameBox.textLimit = GrownChildBranchSignService.MaxBranchNameLength;
        _nameBox.Text = GrownChildBranchSignService.SanitizeBranchName(profile.BranchCustomName);
        _nameBox.OnEnterPressed += _ => ConfirmAndClose(useDefault: false);

        RecalculateLayout();
        _nameBox.Selected = true;
        Game1.keyboardDispatcher.Subscriber = _nameBox;
    }

    private void RecalculateLayout()
    {
        // QA Fix B (Q18): real viewport (Android ~800px UI, 1280x720 at 140 % UI scale ~914x514); the modal never
        // exceeds the screen and its height follows the wrapped description instead of a fixed 300-360 slot.
        int vw = Math.Max(320, Game1.uiViewport.Width);
        int vh = Math.Max(300, Game1.uiViewport.Height);

        width = Math.Min(660, Math.Max(300, vw - 24));
        int innerW = width - 48;
        GrownChildRegistryService.Instance.TryGetProfile(_childNpcId, out var prof);
        string childName = prof?.DisplayName ?? string.Empty;

        _titleText = TruncateToWidth(
            I18n.Get("grown_child.branch_sign.modal_title", new { childName }),
            Game1.dialogueFont,
            innerW - 40f); // room for the upper-right close button
        _hintText = I18n.Get("grown_child.branch_sign.modal_hint", new { max = GrownChildBranchSignService.MaxBranchNameLength.ToString() });

        _lblAccept = I18n.Get("grown_child.branch_sign.btn_accept");
        _lblDefault = I18n.Get("grown_child.branch_sign.btn_default");
        _lblCancel = Game1.content.LoadString("Strings\\UI:Cancel");

        // Fixed vertical blocks: top pad + title + separator, text box, hint row, buttons, bottom pad
        const int topPad = 22, boxH = 48, btnH = 46, bottomPad = 20;
        int smallLine = Game1.smallFont.LineSpacing;
        int fixedH = topPad + Game1.dialogueFont.LineSpacing + 6 + 2 + 10 + 12 + boxH + 6 + smallLine + 12 + btnH + bottomPad;
        int maxH = vh - 24;

        string wrapped = Game1.parseText(
            I18n.Get("grown_child.branch_sign.modal_desc", new { defaultName = _defaultSuggestedName }),
            Game1.smallFont,
            innerW);
        int maxSubtitleLines = Math.Max(1, (maxH - fixedH) / Math.Max(1, smallLine));
        _subtitleWrapped = ClipToMaxLines(wrapped, maxSubtitleLines);
        int subtitleH = (int)Math.Ceiling(Game1.smallFont.MeasureString(_subtitleWrapped).Y);

        height = Math.Min(maxH, fixedH + subtitleH);
        xPositionOnScreen = (vw - width) / 2;
        yPositionOnScreen = Math.Max(12, (vh - height) / 2);
        initializeUpperRightCloseButton();

        int lx = xPositionOnScreen + 24;
        _titleY = yPositionOnScreen + topPad;
        _sepY = _titleY + Game1.dialogueFont.LineSpacing + 6;
        _subtitleY = _sepY + 2 + 10;

        _nameBox.X = lx;
        _nameBox.Y = _subtitleY + subtitleH + 12;
        _nameBox.Width = Math.Max(200, innerW);
        _nameBox.Height = boxH;

        _hintY = _nameBox.Y + boxH + 6;

        int btnGap = 10;
        int btnY = _hintY + smallLine + 12;
        int btnW = (innerW - btnGap * 2) / 3;
        _btnAccept = new Rectangle(lx, btnY, btnW, btnH);
        _btnDefault = new Rectangle(lx + btnW + btnGap, btnY, btnW, btnH);
        _btnCancel = new Rectangle(lx + (btnW + btnGap) * 2, btnY, innerW - (btnW + btnGap) * 2, btnH);

        FitButtonLabel(0, _btnAccept, _lblAccept);
        FitButtonLabel(1, _btnDefault, _lblDefault);
        FitButtonLabel(2, _btnCancel, _lblCancel);

        _lastSeenText = null;
        RefreshCounterAndHint();
        BuildGamepadComponents();
    }

    private void FitButtonLabel(int index, Rectangle rect, string label)
    {
        string fit = TruncateToWidth(label, Game1.smallFont, Math.Max(24f, rect.Width - 16f));
        Vector2 sz = Game1.smallFont.MeasureString(fit);
        _btnFit[index] = fit;
        _btnTextPos[index] = new Vector2(
            (float)Math.Round(rect.X + (rect.Width - sz.X) * 0.5f),
            (float)Math.Round(rect.Y + (rect.Height - sz.Y) * 0.5f));
    }

    /// <summary>Recomputed only when the TextBox text changes (never per frame).</summary>
    private void RefreshCounterAndHint()
    {
        string text = _nameBox.Text ?? string.Empty;
        if (ReferenceEquals(text, _lastSeenText))
            return;
        _lastSeenText = text;

        _countStr = text.Length.ToString() + "/" + GrownChildBranchSignService.MaxBranchNameLength.ToString();
        float countW = Game1.smallFont.MeasureString(_countStr).X;
        _countX = xPositionOnScreen + width - 24 - countW;
        float hintMaxW = Math.Max(60f, width - 48f - countW - 12f);
        _fitHint = TruncateToWidth(_hintText, Game1.smallFont, hintMaxW);
    }

    private static string ClipToMaxLines(string wrapped, int maxLines)
    {
        if (string.IsNullOrEmpty(wrapped) || maxLines <= 0)
            return string.Empty;
        int idx = -1;
        for (int line = 0; line < maxLines; line++)
        {
            idx = wrapped.IndexOf('\n', idx + 1);
            if (idx < 0)
                return wrapped;
        }
        return wrapped.Substring(0, idx).TrimEnd() + "...";
    }

    private void BuildGamepadComponents()
    {
        allClickableComponents = new List<ClickableComponent>();
        int cid = 7400;
        void AddComp(Rectangle r, string name)
        {
            if (r == Rectangle.Empty) return;
            allClickableComponents.Add(new ClickableComponent(r, name)
            {
                myID = cid++,
                upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                rightNeighborID = ClickableComponent.SNAP_AUTOMATIC
            });
        }

        AddComp(new Rectangle(_nameBox.X, _nameBox.Y, _nameBox.Width, _nameBox.Height), "nameBox");
        AddComp(_btnAccept, "btnAccept");
        AddComp(_btnDefault, "btnDefault");
        AddComp(_btnCancel, "btnCancel");
        if (upperRightCloseButton != null)
            allClickableComponents.Add(upperRightCloseButton);

        if (Game1.options.SnappyMenus && allClickableComponents.Count > 0)
        {
            currentlySnappedComponent = allClickableComponents[1];
            snapCursorToCurrentSnappedComponent();
        }
    }

    private void ReleaseKeyboardFocus()
    {
        _nameBox.Selected = false;
        if (ReferenceEquals(Game1.keyboardDispatcher.Subscriber, _nameBox))
            Game1.keyboardDispatcher.Subscriber = null;
    }

    private void ConfirmAndClose(bool useDefault)
    {
        if (_dispatched)
            return;
        _dispatched = true;

        string raw = useDefault ? string.Empty : (_nameBox.Text ?? string.Empty);
        if (GrownChildRegistryService.Instance.TryGetProfile(_childNpcId, out var liveProf) && liveProf != null)
        {
            GrownChildBranchSignService.Instance.ApplyBranchName(
                liveProf,
                raw,
                ensureSignPlaced: true,
                actingFarmer: _owner,
                showLocalFeedback: true);
        }

        ReleaseKeyboardFocus();
        exitThisMenuNoSound();
        ReturnToCaller();
    }

    private void CancelAndClose()
    {
        if (_dispatched)
            return;
        _dispatched = true;

        Game1.playSound("bigDeSelect");
        ReleaseKeyboardFocus();
        exitThisMenuNoSound();
        ReturnToCaller();
    }

    private void ReturnToCaller()
    {
        if (_onClosedReturn == null)
            return;

        var cb = _onClosedReturn;
        GrownChildMenuLauncher.Enqueue(
            tag: $"BranchNameReturn:{_childNpcId}",
            owner: _owner,
            openAction: cb,
            fromQuestionDialogue: false);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
        {
            CancelAndClose();
            return;
        }

        _nameBox.Update();
        Rectangle boxRect = new(_nameBox.X, _nameBox.Y, _nameBox.Width, _nameBox.Height);
        if (boxRect.Contains(x, y))
        {
            _nameBox.SelectMe();
            Game1.keyboardDispatcher.Subscriber = _nameBox;
            return;
        }

        if (_btnAccept.Contains(x, y))
        {
            ConfirmAndClose(useDefault: false);
            return;
        }
        if (_btnDefault.Contains(x, y))
        {
            ConfirmAndClose(useDefault: true);
            return;
        }
        if (_btnCancel.Contains(x, y))
        {
            CancelAndClose();
            return;
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape)
        {
            CancelAndClose();
            return;
        }
        if (key == Keys.Enter)
        {
            ConfirmAndClose(useDefault: false);
            return;
        }

        if (!_nameBox.Selected)
            base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.B)
        {
            CancelAndClose();
            return;
        }
        base.receiveGamePadButton(b);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        string current = _nameBox.Text ?? string.Empty;
        if (ReferenceEquals(current, _lastSeenText))
            return; // unchanged since the last check: 0 work per tick
        string cleaned = GrownChildBranchSignService.StripForbiddenBranchNameCharsLive(current);
        if (!string.Equals(current, cleaned, StringComparison.Ordinal))
        {
            _nameBox.limitWidth = false;
            _nameBox.Text = cleaned;
        }
        RefreshCounterAndHint();
    }

    public override void draw(SpriteBatch b)
    {
        int mx = Game1.getMouseX(true);
        int my = Game1.getMouseY(true);

        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.65f);

        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            xPositionOnScreen, yPositionOnScreen, width, height, new Color(252, 242, 218));

        int lx = xPositionOnScreen + 24;

        // Dialogue title at crisp 1.0f
        b.DrawString(Game1.dialogueFont, _titleText, new Vector2(lx, _titleY), new Color(76, 38, 16));
        b.Draw(Game1.staminaRect, new Rectangle(lx, _sepY, width - 48, 2), new Color(182, 146, 100));

        // Description strictly with smallFont at 1.0f (0 drawTextWithShadow on smallFont)
        b.DrawString(Game1.smallFont, _subtitleWrapped, new Vector2(lx, _subtitleY), Game1.textColor);

        _nameBox.Draw(b);

        // Character counter + hint strictly at 1.0f (precomputed when the text changes)
        b.DrawString(Game1.smallFont, _fitHint, new Vector2(lx, _hintY), new Color(104, 72, 40));
        b.DrawString(Game1.smallFont, _countStr, new Vector2(_countX, _hintY), new Color(104, 72, 40));

        DrawCleanButton(b, _btnAccept, 0, new Color(204, 238, 194), mx, my);
        DrawCleanButton(b, _btnDefault, 1, new Color(246, 230, 190), mx, my);
        DrawCleanButton(b, _btnCancel, 2, new Color(238, 214, 196), mx, my);

        upperRightCloseButton?.draw(b);
        drawMouse(b);
    }

    private void DrawCleanButton(SpriteBatch b, Rectangle rect, int index, Color tint, int mx, int my)
    {
        bool hov = rect.Contains(mx, my);
        Color drawTint = hov ? Color.Lerp(tint, Color.White, 0.35f) : tint;
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            rect.X, rect.Y, rect.Width, rect.Height, drawTint, 1f, drawShadow: false);
        b.DrawString(Game1.smallFont, _btnFit[index] ?? string.Empty, _btnTextPos[index], new Color(64, 30, 12));
    }

    private static string TruncateToWidth(string text, SpriteFont font, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f)
            return string.Empty;
        if (font.MeasureString(text).X <= maxWidth)
            return text;

        const string ellipsis = "...";
        float ellW = font.MeasureString(ellipsis).X;
        int len = text.Length;
        while (len > 1 && font.MeasureString(text.Substring(0, len)).X + ellW > maxWidth)
            len--;
        return text.Substring(0, len).TrimEnd() + ellipsis;
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        RecalculateLayout();
    }

    protected override void cleanupBeforeExit()
    {
        ReleaseKeyboardFocus();
        base.cleanupBeforeExit();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void emergencyShutDown()
    {
        ReleaseKeyboardFocus();
        base.emergencyShutDown();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }
}
