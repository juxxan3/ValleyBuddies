namespace ValleyBuddies.Systems;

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

/// <summary>
/// v6.7.0 Companion Quick Bar 2.0:
/// Compact visual Quick Bar with 32x32 portrait, heart level, multi-companion switcher (< / > / Q / E / LB / RB),
/// 1-7 keyboard hotkeys with corner badges, backpack item count pill (X/6), and polished gold hover frames.
/// Full mouse (ui_scale: true), keyboard, gamepad/Steam Deck, and Android touch support.
/// </summary>
public sealed class CompanionQuickBarMenu : IClickableMenu
{
    private const int ButtonSize = 64;
    private const int ButtonGap = 12;
    private const int BarPaddingX = 24;
    private const int BarPaddingTop = 62;
    private const int BarPaddingBottom = 20;

    private readonly Farmer _farmer;
    private readonly List<NPC> _companions = new();
    private readonly string[] _buttonNames;
    private readonly List<ClickableComponent> _buttons;
    private ClickableTextureComponent? _prevCompanionBtn;
    private ClickableTextureComponent? _nextCompanionBtn;

    private NPC _npc;
    private int _activeCompanionIndex;
    private string _hoverText = string.Empty;
    private bool _isFollowing;

    private static string[] ResolveButtonNames()
    {
        return ModEntry.Config?.EnableCompanionBackpack != false
            ? new[] { "follow_toggle", "whistle", "affection", "hub", "journal", "backpack", "dismiss" }
            : new[] { "follow_toggle", "whistle", "affection", "hub", "journal", "dismiss" };
    }

    private static int ComputeBarWidth(int buttonCount)
    {
        int ideal = BarPaddingX * 2 + buttonCount * ButtonSize + (buttonCount - 1) * ButtonGap;
        int maxViewport = Math.Max(320, Game1.uiViewport.Width - 32);
        return CompanionUiTheme.ClampSize(ideal, Math.Min(ideal, maxViewport), maxViewport);
    }

    public CompanionQuickBarMenu(NPC npc, Farmer farmer)
        : base(0, 0,
            ComputeBarWidth(ResolveButtonNames().Length),
            BarPaddingTop + ButtonSize + BarPaddingBottom,
            showUpperRightCloseButton: false)
    {
        _farmer = farmer;
        _npc = npc;
        _buttonNames = ResolveButtonNames();
        _buttons = new List<ClickableComponent>(_buttonNames.Length);

        PopulateCompanionRoster(npc);
        RefreshFollowFlag();

        xPositionOnScreen = (Game1.uiViewport.Width - width) / 2;
        yPositionOnScreen = Math.Max(48, Game1.uiViewport.Height - height - 128);

        BuildButtons();
        RegisterClickableComponents();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    private void PopulateCompanionRoster(NPC initialNpc)
    {
        _companions.Clear();
        var snaps = NpcActionExecutor.Instance.GetCompanionHudSnapshots(_farmer.UniqueMultiplayerID);
        for (int i = 0; i < snaps.Count; i++)
        {
            if (snaps[i].PrimaryNpc != null)
                _companions.Add(snaps[i].PrimaryNpc);
        }

        int idx = _companions.FindIndex(c => string.Equals(c.Name, initialNpc.Name, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            _companions.Insert(0, initialNpc);
            idx = 0;
        }

        _activeCompanionIndex = idx;
        _npc = _companions[_activeCompanionIndex];
    }

    private void RefreshFollowFlag()
    {
        if (NpcActionExecutor.Instance.TryGetCompanionInfo(_npc.Name, out var info))
            _isFollowing = info.IsFollowing;
        else
            _isFollowing = NpcActionExecutor.Instance.GetCompanionHudSnapshot(_farmer.UniqueMultiplayerID)?.IsFollowing ?? true;
    }

    private void SwitchCompanion(int delta)
    {
        if (_companions.Count < 2) return;
        _activeCompanionIndex = (_activeCompanionIndex + delta + _companions.Count) % _companions.Count;
        _npc = _companions[_activeCompanionIndex];
        RefreshFollowFlag();
        _hoverText = string.Empty;
        Game1.playSound("shwip");
    }

    private void BuildButtons()
    {
        _buttons.Clear();
        int count = _buttonNames.Length;
        int totalButtonsW = count * ButtonSize + (count - 1) * ButtonGap;
        int startX = xPositionOnScreen + Math.Max(12, (width - totalButtonsW) / 2);
        int startY = yPositionOnScreen + BarPaddingTop;

        for (int i = 0; i < count; i++)
        {
            var btn = new ClickableComponent(
                new Rectangle(startX + i * (ButtonSize + ButtonGap), startY, ButtonSize, ButtonSize),
                _buttonNames[i])
            {
                myID = 100 + i,
                leftNeighborID = i > 0 ? 100 + i - 1 : 100 + count - 1,
                rightNeighborID = i < count - 1 ? 100 + i + 1 : 100
            };
            _buttons.Add(btn);
        }

        if (_companions.Count >= 2)
        {
            int arrowY = yPositionOnScreen + 16;
            _prevCompanionBtn = new ClickableTextureComponent(
                "prev_companion",
                new Rectangle(xPositionOnScreen + 18, arrowY, 32, 32),
                null,
                string.Empty,
                Game1.mouseCursors,
                new Rectangle(352, 495, 12, 11),
                2.4f)
            {
                myID = 200,
                rightNeighborID = 201,
                downNeighborID = 100
            };

            _nextCompanionBtn = new ClickableTextureComponent(
                "next_companion",
                new Rectangle(xPositionOnScreen + width - 50, arrowY, 32, 32),
                null,
                string.Empty,
                Game1.mouseCursors,
                new Rectangle(365, 495, 12, 11),
                2.4f)
            {
                myID = 201,
                leftNeighborID = 200,
                downNeighborID = 100 + Math.Max(0, count - 1)
            };

            if (_buttons.Count > 0)
            {
                _buttons[0].upNeighborID = 200;
                _buttons[_buttons.Count - 1].upNeighborID = 201;
            }
        }
        else
        {
            _prevCompanionBtn = null;
            _nextCompanionBtn = null;
        }
    }

    private void RegisterClickableComponents()
    {
        allClickableComponents = new List<ClickableComponent>();
        foreach (var btn in _buttons)
            allClickableComponents.Add(btn);
        if (_prevCompanionBtn != null)
            allClickableComponents.Add(_prevCompanionBtn);
        if (_nextCompanionBtn != null)
            allClickableComponents.Add(_nextCompanionBtn);
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = _buttons.Count > 0 ? _buttons[0] : null;
        snapCursorToCurrentSnappedComponent();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        width = ComputeBarWidth(_buttonNames.Length);
        xPositionOnScreen = (Game1.uiViewport.Width - width) / 2;
        yPositionOnScreen = Math.Max(48, Game1.uiViewport.Height - height - 128);
        BuildButtons();
        RegisterClickableComponents();
    }

    public override void performHoverAction(int x, int y)
    {
        _hoverText = string.Empty;

        if (_prevCompanionBtn != null && _prevCompanionBtn.containsPoint(x, y))
        {
            _hoverText = I18n.Get("quickbar.switch_companion");
            return;
        }
        if (_nextCompanionBtn != null && _nextCompanionBtn.containsPoint(x, y))
        {
            _hoverText = I18n.Get("quickbar.switch_companion");
            return;
        }

        foreach (var btn in _buttons)
        {
            if (btn.containsPoint(x, y))
            {
                _hoverText = GetTooltipForButton(btn.name);
                break;
            }
        }
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_prevCompanionBtn != null && _prevCompanionBtn.containsPoint(x, y))
        {
            SwitchCompanion(-1);
            return;
        }
        if (_nextCompanionBtn != null && _nextCompanionBtn.containsPoint(x, y))
        {
            SwitchCompanion(1);
            return;
        }

        foreach (var btn in _buttons)
        {
            if (btn.containsPoint(x, y))
            {
                ExecuteAction(btn.name);
                return;
            }
        }

        // Click outside bar closes cleanly
        if (!isWithinBounds(x, y))
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        // Direct 1..7 numeric shortcuts
        int digitIdx = key switch
        {
            Keys.D1 or Keys.NumPad1 => 0,
            Keys.D2 or Keys.NumPad2 => 1,
            Keys.D3 or Keys.NumPad3 => 2,
            Keys.D4 or Keys.NumPad4 => 3,
            Keys.D5 or Keys.NumPad5 => 4,
            Keys.D6 or Keys.NumPad6 => 5,
            Keys.D7 or Keys.NumPad7 => 6,
            _ => -1
        };
        if (digitIdx >= 0 && digitIdx < _buttons.Count)
        {
            ExecuteAction(_buttons[digitIdx].name);
            return;
        }

        // Multi-companion switching via Q / E (leaving Left / Right free for button navigation)
        if (_companions.Count >= 2)
        {
            if (key == Keys.Q)
            {
                SwitchCompanion(-1);
                return;
            }
            if (key == Keys.E)
            {
                SwitchCompanion(1);
                return;
            }
        }

        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.B || b == Buttons.Back)
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        if (_companions.Count >= 2)
        {
            if (b == Buttons.LeftShoulder)
            {
                SwitchCompanion(-1);
                return;
            }
            if (b == Buttons.RightShoulder)
            {
                SwitchCompanion(1);
                return;
            }
        }

        base.receiveGamePadButton(b);
    }

    private string GetTooltipForButton(string name)
    {
        return name switch
        {
            "follow_toggle" => _isFollowing ? I18n.Get("quickbar.wait_here") : I18n.Get("quickbar.follow_me"),
            "whistle" => I18n.Get("quickbar.whistle"),
            "affection" => I18n.Get("quickbar.affection"),
            "hub" => I18n.Get("quickbar.tasks_hub"),
            "journal" => I18n.Get("quickbar.journal"),
            "backpack" => I18n.Get("quickbar.backpack"),
            "dismiss" => I18n.Get("quickbar.dismiss"),
            _ => string.Empty
        };
    }

    private void ExecuteAction(string name)
    {
        exitThisMenuNoSound();
        switch (name)
        {
            case "follow_toggle":
                Game1.playSound("smallSelect");
                NpcActionExecutor.Instance.ToggleFollowOrWaitHere(_npc, _farmer);
                break;
            case "whistle":
                NpcActionExecutor.Instance.TriggerRegroupWhistle(_farmer);
                break;
            case "affection":
                NpcActionExecutor.Instance.TriggerQuickAffection(_npc, _farmer);
                break;
            case "hub":
                Game1.playSound("smallSelect");
                DelayedAction.functionAfterDelay(() =>
                {
                    if (Context.IsWorldReady && !Game1.eventUp && Game1.activeClickableMenu == null)
                        NpcActionExecutor.Instance.ShowFollowerActionMenu(_npc, _farmer);
                }, 80);
                break;
            case "journal":
                Game1.playSound("shwip");
                DelayedAction.functionAfterDelay(() =>
                {
                    if (Context.IsWorldReady && !Game1.eventUp && Game1.activeClickableMenu == null)
                        Game1.activeClickableMenu = new CompanionJournalMenu(_npc.Name);
                }, 60);
                break;
            case "backpack":
                DelayedAction.functionAfterDelay(() =>
                {
                    if (Context.IsWorldReady && !Game1.eventUp && Game1.activeClickableMenu == null)
                        CompanionBackpackService.Instance.OpenBackpack(_npc, _farmer);
                }, 60);
                break;
            case "dismiss":
                Game1.playSound("bigDeSelect");
                NpcActionExecutor.Instance.DismissCompanionFromQuickBar(_npc, _farmer);
                break;
        }
    }

    public override void draw(SpriteBatch b)
    {
        // Subtle parchment panel (does not darken whole world)
        drawTextureBox(
            b,
            Game1.menuTexture,
            new Rectangle(0, 256, 60, 60),
            xPositionOnScreen,
            yPositionOnScreen,
            width,
            height,
            Color.White * 0.97f,
            scale: 1f,
            drawShadow: true);

        int mx = Game1.getMouseX(ui_scale: true);
        int my = Game1.getMouseY(ui_scale: true);

        DrawHeader(b, mx, my);

        int backpackCount = CompanionBackpackService.Instance.GetStoredItemCount(_npc.Name);

        for (int i = 0; i < _buttons.Count; i++)
        {
            var btn = _buttons[i];
            bool hovered = btn.containsPoint(mx, my) || (currentlySnappedComponent == btn && Game1.options.SnappyMenus);

            CompanionUiTheme.DrawCardPanel(
                b,
                btn.bounds,
                hovered ? CompanionUiTheme.CardSelected : CompanionUiTheme.CardFill,
                hovered ? CompanionUiTheme.GoldAccent : CompanionUiTheme.WoodBorder,
                borderPx: hovered ? 3 : 2);

            DrawButtonIcon(b, btn.name, btn.bounds, hovered);

            // Discreet numeric hotkey badge (1..7) in top-left corner
            var numBadge = new Rectangle(btn.bounds.X + 3, btn.bounds.Y + 3, 18, 17);
            CompanionUiTheme.DrawPillBadge(b, numBadge, (i + 1).ToString(), CompanionUiTheme.BadgeFill * 0.88f, Color.White);

            // Backpack item count pill (X/6) in bottom-right corner
            if (btn.name == "backpack" && backpackCount > 0)
            {
                var bpBadge = new Rectangle(btn.bounds.Right - 34, btn.bounds.Bottom - 20, 31, 17);
                CompanionUiTheme.DrawPillBadge(b, bpBadge, $"{backpackCount}/{CompanionBackpackService.MaxSlots}", CompanionUiTheme.BadgeFill, Color.Gold);
            }

            if (hovered && string.IsNullOrEmpty(_hoverText))
                _hoverText = GetTooltipForButton(btn.name);
        }

        if (!string.IsNullOrEmpty(_hoverText))
        {
            drawHoverText(b, CompanionUiTheme.SafeMeasureText(Game1.smallFont, _hoverText), Game1.smallFont);
        }

        drawMouse(b);
    }

    private void DrawHeader(SpriteBatch b, int mx, int my)
    {
        if (_prevCompanionBtn != null)
        {
            bool hovPrev = _prevCompanionBtn.containsPoint(mx, my);
            _prevCompanionBtn.draw(b, hovPrev ? Color.Gold : Color.White, 0.95f);
        }
        if (_nextCompanionBtn != null)
        {
            bool hovNext = _nextCompanionBtn.containsPoint(mx, my);
            _nextCompanionBtn.draw(b, hovNext ? Color.Gold : Color.White, 0.95f);
        }

        int sidePad = _companions.Count >= 2 ? 56 : 24;
        int availW = Math.Max(120, width - sidePad * 2);

        int hearts = _farmer.getFriendshipHeartLevelForNPC(_npc.Name);
        string npcLabel = _npc.displayName ?? _npc.Name;
        if (_companions.Count >= 2)
            npcLabel = $"{npcLabel} ({_activeCompanionIndex + 1}/{_companions.Count})";

        SpriteFont font = Game1.smallFont;
        float nameScale = 0.86f;
        int portraitSz = 32;
        int heartAreaW = 54;
        float maxNameW = Math.Max(50f, availW - portraitSz - 12 - heartAreaW - 10);

        string fittedName = CompanionUiTheme.TruncateWithEllipsis(font, npcLabel, maxNameW, nameScale);
        float nameW = font.MeasureString(fittedName).X * nameScale;
        int totalHeaderW = portraitSz + 10 + (int)Math.Ceiling(nameW) + 10 + heartAreaW;

        int hx = xPositionOnScreen + (width - totalHeaderW) / 2;
        int hy = yPositionOnScreen + 14;

        // Mini portrait (32x32)
        b.Draw(Game1.staminaRect, new Rectangle(hx - 2, hy - 2, portraitSz + 4, portraitSz + 4), CompanionUiTheme.WoodBorder);
        b.Draw(Game1.staminaRect, new Rectangle(hx, hy, portraitSz, portraitSz), CompanionUiTheme.CardFill);
        if (_npc.Portrait != null)
        {
            b.Draw(_npc.Portrait, new Rectangle(hx, hy, portraitSz, portraitSz), new Rectangle(0, 0, 64, 64), Color.White);
        }

        // Companion name
        int nx = hx + portraitSz + 10;
        b.DrawString(font, fittedName, new Vector2(nx + 1, hy + 5), Game1.textShadowColor * 0.35f, 0f, Vector2.Zero, nameScale, SpriteEffects.None, 0.90f);
        b.DrawString(font, fittedName, new Vector2(nx, hy + 4), Game1.textColor, 0f, Vector2.Zero, nameScale, SpriteEffects.None, 0.91f);

        // Hearts pill (native heart sprite + number)
        int heartPillX = nx + (int)Math.Ceiling(nameW) + 10;
        var heartPill = new Rectangle(heartPillX, hy + 5, heartAreaW, 22);
        CompanionUiTheme.DrawPillBadge(b, heartPill, string.Empty, CompanionUiTheme.BadgeFill, Color.White);
        b.Draw(Game1.mouseCursors, new Rectangle(heartPill.X + 7, heartPill.Y + 4, 15, 13), new Rectangle(211, 428, 7, 6), Color.White);
        b.DrawString(font, hearts.ToString(), new Vector2(heartPill.X + 26, heartPill.Y + 1), Color.White, 0f, Vector2.Zero, 0.68f, SpriteEffects.None, 0.96f);
    }

    private void DrawButtonIcon(SpriteBatch b, string name, Rectangle bounds, bool hovered)
    {
        int cx = bounds.Center.X;
        int cy = bounds.Center.Y;
        float bump = hovered ? 1.1f : 1.0f;

        switch (name)
        {
            case "follow_toggle":
                Rectangle src = _isFollowing ? new Rectangle(434, 475, 9, 9) : new Rectangle(365, 495, 12, 11);
                b.Draw(Game1.mouseCursors, new Vector2(cx, cy), src, Color.White, 0f, new Vector2(src.Width / 2f, src.Height / 2f), 3.2f * bump, SpriteEffects.None, 0.92f);
                break;
            case "whistle":
                Rectangle wSrc = new Rectangle(395, 497, 3, 8);
                b.Draw(Game1.mouseCursors, new Vector2(cx, cy), wSrc, Color.Gold, 0f, new Vector2(1.5f, 4f), 3.6f * bump, SpriteEffects.None, 0.92f);
                break;
            case "affection":
                Rectangle hSrc = new Rectangle(211, 428, 7, 6);
                b.Draw(Game1.mouseCursors, new Vector2(cx, cy), hSrc, Color.White, 0f, new Vector2(3.5f, 3f), 4.0f * bump, SpriteEffects.None, 0.92f);
                break;
            case "hub":
                Rectangle qSrc = new Rectangle(383, 493, 11, 14);
                b.Draw(Game1.mouseCursors, new Vector2(cx, cy), qSrc, Color.White, 0f, new Vector2(5.5f, 7f), 2.4f * bump, SpriteEffects.None, 0.92f);
                break;
            case "journal":
                var bookData = ItemRegistry.GetDataOrErrorItem("(O)102");
                if (bookData != null)
                {
                    Rectangle bSrc = bookData.GetSourceRect();
                    b.Draw(bookData.GetTexture(), new Vector2(cx, cy), bSrc, Color.White, 0f, new Vector2(bSrc.Width / 2f, bSrc.Height / 2f), 2.3f * bump, SpriteEffects.None, 0.92f);
                }
                break;
            case "backpack":
                var chestData = ItemRegistry.GetDataOrErrorItem("(BC)130");
                if (chestData != null)
                {
                    Rectangle cSrc = chestData.GetSourceRect();
                    b.Draw(chestData.GetTexture(), new Vector2(cx, cy), cSrc, Color.White, 0f, new Vector2(cSrc.Width / 2f, cSrc.Height / 2f), 1.55f * bump, SpriteEffects.None, 0.92f);
                }
                break;
            case "dismiss":
                Rectangle xSrc = new Rectangle(337, 494, 12, 12);
                b.Draw(Game1.mouseCursors, new Vector2(cx, cy), xSrc, Color.White, 0f, new Vector2(6f, 6f), 2.6f * bump, SpriteEffects.None, 0.92f);
                break;
        }
    }
}
