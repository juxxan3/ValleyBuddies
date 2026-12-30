namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Execution;
using ValleyBuddies.Memory;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.7.0 Companion Memory Journal 2.0 (Cuaderno de Recuerdos):
/// Responsive parchment IClickableMenu with 3 filter tabs (All / With Memories / Close 4+),
/// accent-insensitive live search box, relationship badge, live villager location,
/// 3x2 visual stat cards (including Gifts Witnessed), and last 8 shared memories.
/// Full mouse (ui_scale: true), keyboard, gamepad/Steam Deck, and Android touch support.
/// </summary>
public sealed class CompanionJournalMenu : IClickableMenu
{
    private const int RowHeight = 58;
    private const int LeftColumnWidth = 312;

    private enum JournalFilterTab
    {
        All = 0,
        WithMemories = 1,
        CloseFriends = 2
    }

    private sealed class JournalEntry
    {
        public string NpcName { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public NPC? Npc { get; init; }
        public int Hearts { get; init; }
        public string RelationshipKey { get; init; } = "journal.rel.neighbor";
        public Color RelationshipBadgeColor { get; init; } = CompanionUiTheme.BadgeFill;
        public CompanionStatsRecord Stats { get; init; } = new();
        /// <summary>The last day together and where it was, in the player's language.</summary>
        public string LastSeen { get; init; } = string.Empty;
        public List<string> Memories { get; init; } = new();
        public bool HasModHistory { get; init; }
    }

    private readonly List<JournalEntry> _allEntries = new();
    private readonly List<JournalEntry> _filteredEntries = new();
    private readonly List<ClickableComponent> _rowButtons = new();
    private readonly List<ClickableComponent> _tabButtons = new(3);

    private TextBox? _searchBox;
    private Rectangle _searchBounds;
    private ClickableComponent? _clearSearchBtn;
    private ClickableTextureComponent? _upArrow;
    private ClickableTextureComponent? _downArrow;

    private JournalFilterTab _activeTab = JournalFilterTab.All;
    private string _lastSearchText = string.Empty;
    private int _visibleRows = 6;
    private int _scrollIndex;
    private int _selectedIndex;

    public bool IsSearchFocused => _searchBox?.Selected == true;

    public CompanionJournalMenu(string? focusNpcName = null)
        : base(0, 0,
            CompanionUiTheme.ClampSize(Game1.uiViewport.Width - 56, 700, 1020),
            CompanionUiTheme.ClampSize(Game1.uiViewport.Height - 40, 560, 720),
            showUpperRightCloseButton: true)
    {
        xPositionOnScreen = Math.Max(16, (Game1.uiViewport.Width - width) / 2);
        yPositionOnScreen = Math.Max(16, (Game1.uiViewport.Height - height) / 2);

        InitSearchBox();
        LoadEntries(focusNpcName);
        BuildComponents();
        RegisterClickableComponents();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    private void InitSearchBox()
    {
        try
        {
            Texture2D tex = Game1.content.Load<Texture2D>("LooseSprites\\textBox");
            _searchBox = new TextBox(tex, null, Game1.smallFont, Game1.textColor)
            {
                Text = string.Empty,
                limitWidth = false,
                textLimit = 28
            };
        }
        catch
        {
            _searchBox = null;
        }
    }

    private void ReleaseSearchBox()
    {
        if (_searchBox != null)
        {
            _searchBox.Selected = false;
            if (ReferenceEquals(Game1.keyboardDispatcher.Subscriber, _searchBox))
                Game1.keyboardDispatcher.Subscriber = null;
        }
    }

    protected override void cleanupBeforeExit()
    {
        ReleaseSearchBox();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        ReleaseSearchBox();
        base.emergencyShutDown();
    }

    private void LoadEntries(string? focusNpcName)
    {
        _allEntries.Clear();
        var memory = ModEntry.Memory;
        var player = Game1.player;

        var candidateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (memory != null)
        {
            foreach (var name in memory.GetAllTrackedNpcNames())
                candidateNames.Add(name);
        }

        if (player != null)
        {
            foreach (var kv in player.friendshipData.Pairs)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                    candidateNames.Add(kv.Key);
            }
        }

        if (!string.IsNullOrWhiteSpace(focusNpcName))
            candidateNames.Add(focusNpcName);

        foreach (string name in candidateNames)
        {
            NPC? npc = Game1.getCharacterFromName(name);
            if (npc == null && memory?.GetStats(name) == null && (memory?.GetRecentEvents(name, 1).Count ?? 0) == 0)
                continue;
            if (npc != null && !npc.IsVillager)
                continue;

            int hearts = player != null ? player.getFriendshipHeartLevelForNPC(name) : 0;
            var (relKey, relColor) = ResolveRelationshipBadge(player, npc?.Name ?? name, hearts);
            var stats = memory?.GetStats(name) ?? new CompanionStatsRecord();
            var memories = memory?.GetRecentEvents(name, 8) ?? new List<string>();
            bool hasModHistory = stats.DaysTogether > 0
                || stats.OutingsCount > 0
                || stats.PicnicsCount > 0
                || stats.MineFloorsExplored > 0
                || stats.FarmTasksHelped > 0
                || stats.GiftsWitnessed > 0
                || memories.Count > 0;

            _allEntries.Add(new JournalEntry
            {
                NpcName = npc?.Name ?? name,
                DisplayName = npc?.displayName ?? name,
                Npc = npc,
                Hearts = hearts,
                RelationshipKey = relKey,
                RelationshipBadgeColor = relColor,
                Stats = stats,
                LastSeen = LastSeenOf(stats),
                Memories = memories,
                HasModHistory = hasModHistory
            });
        }

        _allEntries.Sort((a, b) =>
        {
            int histCmp = b.HasModHistory.CompareTo(a.HasModHistory);
            if (histCmp != 0) return histCmp;
            int daysCmp = b.Stats.DaysTogether.CompareTo(a.Stats.DaysTogether);
            if (daysCmp != 0) return daysCmp;
            int heartCmp = b.Hearts.CompareTo(a.Hearts);
            if (heartCmp != 0) return heartCmp;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        ApplyFilters(focusNpcName);
    }

    private static (string Key, Color Bg) ResolveRelationshipBadge(Farmer? player, string npcName, int hearts)
    {
        if (player != null)
        {
            bool hasFs = player.friendshipData.TryGetValue(npcName, out var fs);
            bool isRoommate = hasFs && fs != null && fs.IsRoommate();
            if (isRoommate)
                return ("journal.rel.roommate", new Color(78, 120, 152));

            bool isSpouse = string.Equals(player.spouse, npcName, StringComparison.OrdinalIgnoreCase)
                || (hasFs && fs != null && fs.IsMarried());
            if (isSpouse)
                return ("journal.rel.spouse", new Color(182, 58, 86));

            if (hasFs && fs != null && fs.IsDating())
                return ("journal.rel.dating", new Color(196, 84, 128));
        }

        if (hearts >= 8)
            return ("journal.rel.best_friend", new Color(172, 118, 34));
        if (hearts >= 4)
            return ("journal.rel.friend", new Color(76, 134, 72));
        return ("journal.rel.neighbor", CompanionUiTheme.BadgeFill);
    }

    private void ApplyFilters(string? preserveNpcName = null)
    {
        if (string.IsNullOrWhiteSpace(preserveNpcName) && _selectedIndex >= 0 && _selectedIndex < _filteredEntries.Count)
        {
            preserveNpcName = _filteredEntries[_selectedIndex].NpcName;
        }

        _filteredEntries.Clear();
        string query = (_searchBox?.Text ?? string.Empty).Trim();
        CompareInfo cmp = CultureInfo.InvariantCulture.CompareInfo;

        foreach (var entry in _allEntries)
        {
            if (_activeTab == JournalFilterTab.WithMemories && !entry.HasModHistory)
                continue;
            if (_activeTab == JournalFilterTab.CloseFriends && entry.Hearts < 4)
                continue;

            if (!string.IsNullOrEmpty(query))
            {
                bool matchDisplay = cmp.IndexOf(entry.DisplayName, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
                bool matchInternal = cmp.IndexOf(entry.NpcName, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
                if (!matchDisplay && !matchInternal)
                    continue;
            }

            _filteredEntries.Add(entry);
        }

        _selectedIndex = 0;
        _scrollIndex = 0;

        if (!string.IsNullOrWhiteSpace(preserveNpcName))
        {
            int foundIdx = _filteredEntries.FindIndex(e =>
                string.Equals(e.NpcName, preserveNpcName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(e.DisplayName, preserveNpcName, StringComparison.OrdinalIgnoreCase));
            if (foundIdx >= 0)
            {
                _selectedIndex = foundIdx;
                EnsureSelectedVisible();
            }
        }
    }

    private void BuildComponents()
    {
        _tabButtons.Clear();
        _rowButtons.Clear();

        int leftX = xPositionOnScreen + 24;
        int colW = LeftColumnWidth - 16;

        // 3 Filter tabs at top-left
        int tabY = yPositionOnScreen + 68;
        int tabGap = 4;
        int tabW = (colW - tabGap * 2) / 3;
        int tabH = 30;
        string[] tabNames = { "tab_all", "tab_memories", "tab_close" };
        for (int t = 0; t < 3; t++)
        {
            _tabButtons.Add(new ClickableComponent(
                new Rectangle(leftX + t * (tabW + tabGap), tabY, tabW, tabH),
                tabNames[t])
            {
                myID = 150 + t,
                leftNeighborID = t > 0 ? 150 + t - 1 : -1,
                rightNeighborID = t < 2 ? 150 + t + 1 : -1,
                downNeighborID = 200
            });
        }

        // Compact search box right below tabs (clean gap before X button)
        int searchY = tabY + tabH + 8;
        int clearW = 30;
        int searchW = colW - clearW - 10;
        _searchBounds = new Rectangle(leftX, searchY, searchW, 48);
        if (_searchBox != null)
        {
            _searchBox.X = _searchBounds.X;
            _searchBox.Y = _searchBounds.Y;
            _searchBox.Width = _searchBounds.Width;
            _searchBox.Height = _searchBounds.Height;
        }

        _clearSearchBtn = new ClickableComponent(
            new Rectangle(_searchBounds.Right + 8, searchY + 9, clearW, 30),
            "clear_search")
        {
            myID = 160
        };

        // Dynamic visible rows to adapt cleanly to 520..680 height (720p / Split-Screen / Android / 4K)
        int listY = searchY + 54;
        int listBottom = yPositionOnScreen + height - 38;
        _visibleRows = Math.Max(4, (listBottom - listY) / RowHeight);
        int rowW = colW - 26;

        for (int i = 0; i < _visibleRows; i++)
        {
            var btn = new ClickableComponent(
                new Rectangle(leftX, listY + i * RowHeight, rowW, RowHeight - 5),
                $"row_{i}")
            {
                myID = 200 + i,
                upNeighborID = i > 0 ? 200 + i - 1 : 301,
                downNeighborID = i < _visibleRows - 1 ? 200 + i + 1 : 302,
                rightNeighborID = upperRightCloseButton != null ? upperRightCloseButton.myID : -1
            };
            _rowButtons.Add(btn);
        }

        int arrowX = leftX + rowW + 2;
        _upArrow = new ClickableTextureComponent(
            new Rectangle(arrowX, listY, 26, 28),
            Game1.mouseCursors,
            new Rectangle(421, 459, 11, 12),
            2.2f)
        {
            myID = 301,
            downNeighborID = 200
        };

        _downArrow = new ClickableTextureComponent(
            new Rectangle(arrowX, listY + (_visibleRows - 1) * RowHeight + 24, 26, 28),
            Game1.mouseCursors,
            new Rectangle(421, 472, 11, 12),
            2.2f)
        {
            myID = 302,
            upNeighborID = 200 + _visibleRows - 1
        };

        if (upperRightCloseButton != null)
        {
            upperRightCloseButton.bounds = new Rectangle(xPositionOnScreen + width - 36, yPositionOnScreen - 8, 48, 48);
        }

        EnsureSelectedVisible();
    }

    private void RegisterClickableComponents()
    {
        allClickableComponents = new List<ClickableComponent>();
        foreach (var tab in _tabButtons)
            allClickableComponents.Add(tab);
        foreach (var row in _rowButtons)
            allClickableComponents.Add(row);
        if (_clearSearchBtn != null)
            allClickableComponents.Add(_clearSearchBtn);
        if (_upArrow != null)
            allClickableComponents.Add(_upArrow);
        if (_downArrow != null)
            allClickableComponents.Add(_downArrow);
        if (upperRightCloseButton != null)
            allClickableComponents.Add(upperRightCloseButton);
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = _rowButtons.Count > 0 ? _rowButtons[0] : upperRightCloseButton;
        snapCursorToCurrentSnappedComponent();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        width = CompanionUiTheme.ClampSize(Game1.uiViewport.Width - 56, 700, 1020);
        height = CompanionUiTheme.ClampSize(Game1.uiViewport.Height - 40, 560, 720);
        xPositionOnScreen = Math.Max(16, (Game1.uiViewport.Width - width) / 2);
        yPositionOnScreen = Math.Max(16, (Game1.uiViewport.Height - height) / 2);
        BuildComponents();
        RegisterClickableComponents();
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (_searchBox != null && _searchBox.Text != _lastSearchText)
        {
            _lastSearchText = _searchBox.Text ?? string.Empty;
            ApplyFilters();
        }
    }

    private void EnsureSelectedVisible()
    {
        int maxScroll = Math.Max(0, _filteredEntries.Count - _visibleRows);
        _scrollIndex = Math.Clamp(_scrollIndex, 0, maxScroll);

        if (_selectedIndex < _scrollIndex)
            _scrollIndex = _selectedIndex;
        else if (_selectedIndex >= _scrollIndex + _visibleRows)
            _scrollIndex = Math.Clamp(_selectedIndex - _visibleRows + 1, 0, maxScroll);
    }

    private void ScrollBy(int delta)
    {
        int maxScroll = Math.Max(0, _filteredEntries.Count - _visibleRows);
        int next = Math.Clamp(_scrollIndex + delta, 0, maxScroll);
        if (next != _scrollIndex)
        {
            _scrollIndex = next;
            Game1.playSound("shiny4");
        }
    }

    private void MoveSelection(int delta)
    {
        if (_filteredEntries.Count == 0) return;
        int maxIdx = Math.Max(0, _filteredEntries.Count - 1);
        int next = Math.Clamp(_selectedIndex + delta, 0, maxIdx);
        if (next != _selectedIndex)
        {
            _selectedIndex = next;
            EnsureSelectedVisible();
            if (Game1.options.SnappyMenus)
            {
                int visRow = _selectedIndex - _scrollIndex;
                if (visRow >= 0 && visRow < _rowButtons.Count)
                {
                    currentlySnappedComponent = _rowButtons[visRow];
                    snapCursorToCurrentSnappedComponent();
                }
            }
            Game1.playSound("smallSelect");
        }
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (direction > 0) ScrollBy(-1);
        else if (direction < 0) ScrollBy(1);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
        {
            if (_searchBox != null) _searchBox.Selected = false;
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        // Search box focus handling (ui_scale-safe)
        if (_searchBox != null)
        {
            if (_clearSearchBtn != null && _clearSearchBtn.containsPoint(x, y) && !string.IsNullOrEmpty(_searchBox.Text))
            {
                _searchBox.Text = string.Empty;
                _lastSearchText = string.Empty;
                _searchBox.Selected = false;
                ApplyFilters();
                Game1.playSound("smallSelect");
                return;
            }

            bool clickedSearch = _searchBounds.Contains(x, y);
            if (clickedSearch)
            {
                _searchBox.SelectMe();
                Game1.playSound("smallSelect");
                return;
            }
            _searchBox.Selected = false;
        }

        // Filter tabs
        for (int t = 0; t < _tabButtons.Count; t++)
        {
            if (_tabButtons[t].containsPoint(x, y))
            {
                var nextTab = (JournalFilterTab)t;
                if (_activeTab != nextTab)
                {
                    _activeTab = nextTab;
                    ApplyFilters();
                    Game1.playSound("smallSelect");
                }
                return;
            }
        }

        if (_upArrow != null && _upArrow.containsPoint(x, y))
        {
            ScrollBy(-1);
            return;
        }

        if (_downArrow != null && _downArrow.containsPoint(x, y))
        {
            ScrollBy(1);
            return;
        }

        for (int i = 0; i < _rowButtons.Count; i++)
        {
            int entryIdx = _scrollIndex + i;
            if (entryIdx >= _filteredEntries.Count) break;
            if (_rowButtons[i].containsPoint(x, y))
            {
                _selectedIndex = entryIdx;
                Game1.playSound("smallSelect");
                return;
            }
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_searchBox != null && _searchBox.Selected)
        {
            if (key == Keys.Escape || key == Keys.Enter)
            {
                _searchBox.Selected = false;
            }
            return;
        }

        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        if (key == Keys.Up || key == Keys.W)
        {
            MoveSelection(-1);
            return;
        }

        if (key == Keys.Down || key == Keys.S)
        {
            MoveSelection(1);
            return;
        }

        if (key == Keys.PageUp)
        {
            ScrollBy(-_visibleRows);
            return;
        }

        if (key == Keys.PageDown)
        {
            ScrollBy(_visibleRows);
            return;
        }

        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.B || b == Buttons.Back)
        {
            if (_searchBox != null) _searchBox.Selected = false;
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        if (b == Buttons.DPadUp || b == Buttons.LeftThumbstickUp)
        {
            MoveSelection(-1);
            return;
        }

        if (b == Buttons.DPadDown || b == Buttons.LeftThumbstickDown)
        {
            MoveSelection(1);
            return;
        }

        if (b == Buttons.LeftShoulder)
        {
            int nextTab = ((int)_activeTab + 2) % 3;
            _activeTab = (JournalFilterTab)nextTab;
            ApplyFilters();
            Game1.playSound("shwip");
            return;
        }

        if (b == Buttons.RightShoulder)
        {
            int nextTab = ((int)_activeTab + 1) % 3;
            _activeTab = (JournalFilterTab)nextTab;
            ApplyFilters();
            Game1.playSound("shwip");
            return;
        }

        base.receiveGamePadButton(b);
    }

    public override void draw(SpriteBatch b)
    {
        // Dim background softly (uiViewport-safe across UI zoom / split-screen)
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.45f);

        // Main parchment box
        drawTextureBox(
            b,
            Game1.menuTexture,
            new Rectangle(0, 256, 60, 60),
            xPositionOnScreen,
            yPositionOnScreen,
            width,
            height,
            Color.White,
            scale: 1f,
            drawShadow: true);

        // Title header
        string title = CompanionUiTheme.SafeMeasureText(Game1.dialogueFont, I18n.Get("journal.title"));
        Vector2 titleSz = Game1.dialogueFont.MeasureString(title) * 0.76f;
        Utility.drawTextWithShadow(
            b,
            title,
            Game1.dialogueFont,
            new Vector2(xPositionOnScreen + (width - titleSz.X) / 2f, yPositionOnScreen + 16),
            Game1.textColor,
            0.76f);

        int mx = Game1.getMouseX(ui_scale: true);
        int my = Game1.getMouseY(ui_scale: true);

        // Vertical divider between left roster and right details
        int dividerX = xPositionOnScreen + LeftColumnWidth + 18;
        b.Draw(Game1.staminaRect, new Rectangle(dividerX, yPositionOnScreen + 66, 3, height - 88), CompanionUiTheme.WoodBorder * 0.30f);

        DrawLeftControlsAndRoster(b, mx, my);
        DrawRightDetails(b, dividerX + 18);

        upperRightCloseButton?.draw(b);
        drawMouse(b);
    }

    private void DrawLeftControlsAndRoster(SpriteBatch b, int mx, int my)
    {
        // 3 Filter Tabs
        string[] tabLabels =
        {
            I18n.Get("journal.tab.all"),
            I18n.Get("journal.tab.memories"),
            I18n.Get("journal.tab.close")
        };

        for (int t = 0; t < _tabButtons.Count; t++)
        {
            var rect = _tabButtons[t].bounds;
            bool isActive = (int)_activeTab == t;
            bool isHovered = rect.Contains(mx, my);

            Color fill = isActive ? CompanionUiTheme.CardSelected : (isHovered ? CompanionUiTheme.CardHover : CompanionUiTheme.CardFill);
            Color border = isActive ? CompanionUiTheme.GoldAccent : CompanionUiTheme.WoodBorder;
            CompanionUiTheme.DrawCardPanel(b, rect, fill, border, borderPx: isActive ? 2 : 1);

            string fitted = CompanionUiTheme.TruncateWithEllipsis(Game1.smallFont, tabLabels[t], rect.Width - 6, 0.68f);
            Vector2 sz = Game1.smallFont.MeasureString(fitted) * 0.68f;
            Vector2 pos = new(rect.X + (rect.Width - sz.X) / 2f, rect.Y + (rect.Height - sz.Y) / 2f + 1f);
            b.DrawString(Game1.smallFont, fitted, pos, Game1.textColor, 0f, Vector2.Zero, 0.68f, SpriteEffects.None, 0.94f);
        }

        // Search box + placeholder + clear X button
        if (_searchBox != null)
        {
            _searchBox.Draw(b);
            if (string.IsNullOrEmpty(_searchBox.Text) && !_searchBox.Selected)
            {
                string ph = I18n.Get("journal.search_placeholder");
                CompanionUiTheme.DrawEllipsisText(
                    b,
                    Game1.smallFont,
                    ph,
                    new Vector2(_searchBounds.X + 10, _searchBounds.Y + 8),
                    _searchBounds.Width - 18,
                    CompanionUiTheme.MutedText,
                    0.72f);
            }

            if (_clearSearchBtn != null)
            {
                bool hasText = !string.IsNullOrEmpty(_searchBox.Text);
                bool hovX = _clearSearchBtn.containsPoint(mx, my);
                CompanionUiTheme.DrawCardPanel(
                    b,
                    _clearSearchBtn.bounds,
                    hasText && hovX ? CompanionUiTheme.CardSelected : CompanionUiTheme.CardFill,
                    hasText ? CompanionUiTheme.WoodBorder : (CompanionUiTheme.WoodBorder * 0.45f),
                    borderPx: 1);
                b.DrawString(
                    Game1.smallFont,
                    "X",
                    new Vector2(_clearSearchBtn.bounds.X + 9, _clearSearchBtn.bounds.Y + 3),
                    hasText ? Game1.textColor : CompanionUiTheme.MutedText,
                    0f,
                    Vector2.Zero,
                    0.74f,
                    SpriteEffects.None,
                    0.94f);
            }
        }

        if (_filteredEntries.Count == 0)
        {
            string empty = CompanionUiTheme.SafeMeasureText(Game1.smallFont, I18n.Get("journal.empty_roster"));
            string wrapped = Game1.parseText(empty, Game1.smallFont, LeftColumnWidth - 36);
            b.DrawString(Game1.smallFont, wrapped, new Vector2(xPositionOnScreen + 28, _searchBounds.Bottom + 20), CompanionUiTheme.MutedText, 0f, Vector2.Zero, 0.80f, SpriteEffects.None, 0.9f);
            return;
        }

        if (_scrollIndex > 0)
            _upArrow?.draw(b);
        if (_scrollIndex + _visibleRows < _filteredEntries.Count)
            _downArrow?.draw(b);

        for (int i = 0; i < _rowButtons.Count; i++)
        {
            int entryIdx = _scrollIndex + i;
            if (entryIdx >= _filteredEntries.Count) break;

            var entry = _filteredEntries[entryIdx];
            var rect = _rowButtons[i].bounds;
            bool selected = entryIdx == _selectedIndex;
            bool hovered = rect.Contains(mx, my);

            CompanionUiTheme.DrawCardPanel(
                b,
                rect,
                selected ? CompanionUiTheme.CardSelected : (hovered ? CompanionUiTheme.CardHover : CompanionUiTheme.CardFill),
                selected ? CompanionUiTheme.GoldAccent : CompanionUiTheme.WoodBorder,
                borderPx: selected ? 2 : 1);

            // Mini portrait (40x40)
            int pSize = 40;
            int px = rect.X + 8;
            int py = rect.Y + (rect.Height - pSize) / 2;
            b.Draw(Game1.staminaRect, new Rectangle(px - 1, py - 1, pSize + 2, pSize + 2), CompanionUiTheme.WoodBorder * 0.7f);
            if (entry.Npc?.Portrait != null)
            {
                b.Draw(entry.Npc.Portrait, new Rectangle(px, py, pSize, pSize), new Rectangle(0, 0, 64, 64), Color.White);
            }

            // Name (safe ellipsis truncation)
            int textX = px + pSize + 8;
            float maxNameW = Math.Max(40f, rect.Right - textX - (entry.HasModHistory ? 26 : 8));
            CompanionUiTheme.DrawEllipsisText(b, Game1.smallFont, entry.DisplayName, new Vector2(textX, rect.Y + 6), maxNameW, Game1.textColor, 0.82f);

            // Heart icon + numeric level
            b.Draw(Game1.mouseCursors, new Vector2(textX, rect.Y + 32), new Rectangle(211, 428, 7, 6), Color.White, 0f, Vector2.Zero, 2.1f, SpriteEffects.None, 0.92f);
            b.DrawString(Game1.tinyFont, entry.Hearts.ToString(), new Vector2(textX + 19, rect.Y + 31), CompanionUiTheme.MutedText);

            if (entry.HasModHistory)
            {
                b.Draw(Game1.mouseCursors, new Vector2(rect.Right - 24, rect.Y + 16), new Rectangle(310, 392, 16, 16), Color.White, 0f, Vector2.Zero, 1.2f, SpriteEffects.None, 0.92f);
            }
        }
    }

    private void DrawRightDetails(SpriteBatch b, int panelX)
    {
        if (_filteredEntries.Count == 0 || _selectedIndex < 0 || _selectedIndex >= _filteredEntries.Count)
            return;

        var entry = _filteredEntries[_selectedIndex];
        int panelY = yPositionOnScreen + 68;
        int panelW = Math.Max(220, (xPositionOnScreen + width - 24) - panelX);

        // Portrait frame
        int portraitBoxSize = 108;
        CompanionUiTheme.DrawCardPanel(b, new Rectangle(panelX, panelY, portraitBoxSize, portraitBoxSize), CompanionUiTheme.CardFill, CompanionUiTheme.WoodBorder, borderPx: 2);
        if (entry.Npc?.Portrait != null)
        {
            b.Draw(
                entry.Npc.Portrait,
                new Rectangle(panelX + 6, panelY + 6, portraitBoxSize - 12, portraitBoxSize - 12),
                new Rectangle(0, 0, 64, 64),
                Color.White);
        }

        // Header: Name + Relationship Badge + Hearts + Live Location
        int headerX = panelX + portraitBoxSize + 14;
        int headerW = Math.Max(120, panelW - portraitBoxSize - 14);

        string relText = I18n.Get(entry.RelationshipKey);
        int relBadgeW = Math.Min(148, Math.Max(78, (int)(Game1.smallFont.MeasureString(CompanionUiTheme.SafeMeasureText(Game1.smallFont, relText)).X * 0.66f) + 18));
        var relBadgeRect = new Rectangle(panelX + panelW - relBadgeW, panelY + 4, relBadgeW, 24);
        CompanionUiTheme.DrawPillBadge(b, relBadgeRect, relText, entry.RelationshipBadgeColor, Color.White);

        float nameMaxW = Math.Max(60f, relBadgeRect.X - headerX - 8);
        CompanionUiTheme.DrawEllipsisText(b, Game1.dialogueFont, entry.DisplayName, new Vector2(headerX, panelY + 2), nameMaxW, Game1.textColor, 0.72f, drawShadow: true);

        // Hearts bar (up to 10 icons + numeric)
        int maxHeartsDraw = Math.Min(10, Math.Max(0, entry.Hearts));
        int heartSpacing = headerW < 250 ? 18 : 21;
        for (int h = 0; h < 10; h++)
        {
            Rectangle hSrc = h < maxHeartsDraw ? new Rectangle(211, 428, 7, 6) : new Rectangle(218, 428, 7, 6);
            b.Draw(Game1.mouseCursors, new Vector2(headerX + h * heartSpacing, panelY + 44), hSrc, Color.White, 0f, Vector2.Zero, 2.2f, SpriteEffects.None, 0.92f);
        }
        b.DrawString(Game1.smallFont, $"{entry.Hearts}", new Vector2(headerX + 10 * heartSpacing + 4, panelY + 39), CompanionUiTheme.MutedText, 0f, Vector2.Zero, 0.78f, SpriteEffects.None, 0.92f);

        // Live current villager location
        string liveLocLine = ResolveLiveLocationText(entry);
        CompanionUiTheme.DrawEllipsisText(b, Game1.smallFont, liveLocLine, new Vector2(headerX, panelY + 68), headerW, new Color(72, 108, 56), 0.72f);

        if (entry.LastSeen.Length > 0)
            CompanionUiTheme.DrawEllipsisText(b, Game1.smallFont, entry.LastSeen, new Vector2(headerX, panelY + 90), headerW, CompanionUiTheme.MutedText, 0.68f);

        // 6 Visual Stat Cards (3x2 grid)
        int statsY = panelY + portraitBoxSize + 12;
        int cardGap = 8;
        int cardW = Math.Max(80, (panelW - cardGap * 2) / 3);
        int cardH = 54;

        (string Label, int Value, int IconKind)[] metrics =
        {
            (I18n.Get("journal.stat.days_together"), entry.Stats.DaysTogether, 0),
            (I18n.Get("journal.stat.outings"), entry.Stats.OutingsCount, 1),
            (I18n.Get("journal.stat.picnics"), entry.Stats.PicnicsCount, 2),
            (I18n.Get("journal.stat.mine_floors"), entry.Stats.MineFloorsExplored, 3),
            (I18n.Get("journal.stat.farm_tasks"), entry.Stats.FarmTasksHelped, 4),
            (I18n.Get("journal.stat.gifts_witnessed"), entry.Stats.GiftsWitnessed, 5)
        };

        for (int m = 0; m < metrics.Length; m++)
        {
            int col = m % 3;
            int row = m / 3;
            var cRect = new Rectangle(panelX + col * (cardW + cardGap), statsY + row * (cardH + cardGap), cardW, cardH);
            CompanionUiTheme.DrawCardPanel(b, cRect, CompanionUiTheme.CardFill, CompanionUiTheme.WoodBorder * 0.75f, borderPx: 1);

            DrawStatCardIcon(b, metrics[m].IconKind, cRect.X + 8, cRect.Y + 8);
            string valStr = metrics[m].Value.ToString();
            b.DrawString(Game1.smallFont, valStr, new Vector2(cRect.X + 32, cRect.Y + 4), Game1.textColor, 0f, Vector2.Zero, 0.90f, SpriteEffects.None, 0.94f);
            CompanionUiTheme.DrawEllipsisText(b, Game1.smallFont, metrics[m].Label, new Vector2(cRect.X + 8, cRect.Y + 30), cRect.Width - 14, CompanionUiTheme.MutedText, 0.64f);
        }

        // Divider before memories
        int memHeaderY = statsY + cardH * 2 + cardGap + 14;
        b.Draw(Game1.staminaRect, new Rectangle(panelX, memHeaderY - 7, panelW, 2), CompanionUiTheme.WoodBorder * 0.25f);

        CompanionUiTheme.DrawEllipsisText(b, Game1.smallFont, I18n.Get("journal.memories_header"), new Vector2(panelX, memHeaderY), panelW, Game1.textColor, 0.84f);

        int memY = memHeaderY + 26;
        int maxBottom = yPositionOnScreen + height - 22;

        if (entry.Memories.Count == 0)
        {
            string noMem = Game1.parseText(CompanionUiTheme.SafeMeasureText(Game1.smallFont, I18n.Get("journal.no_memories")), Game1.smallFont, Math.Max(120, panelW - 12));
            b.DrawString(Game1.smallFont, noMem, new Vector2(panelX, memY + 4), CompanionUiTheme.MutedText, 0f, Vector2.Zero, 0.76f, SpriteEffects.None, 0.92f);
            return;
        }

        // Display up to 8 most recent memories (newest first) in clear, readable localized text
        const float memScale = 0.86f;
        for (int i = entry.Memories.Count - 1; i >= 0; i--)
        {
            if (memY >= maxBottom - 24) break;
            string localized = CompanionMemoryLocalizer.FormatMemoryLine(entry.Memories[i]);
            string rawLine = $"- {localized}";
            string safeRaw = CompanionUiTheme.SafeMeasureText(Game1.smallFont, rawLine);
            string wrapped = Game1.parseText(safeRaw, Game1.smallFont, (int)(Math.Max(140, panelW - 8) / memScale));
            string[] lines = wrapped.Split('\n');
            string display = lines.Length > 2
                ? $"{lines[0]}\n{CompanionUiTheme.TruncateWithEllipsis(Game1.smallFont, lines[1].TrimEnd(), Math.Max(80, panelW - 12), memScale)}"
                : wrapped;

            Vector2 sz = Game1.smallFont.MeasureString(display) * memScale;
            if (memY + sz.Y > maxBottom) break;

            b.DrawString(Game1.smallFont, display, new Vector2(panelX, memY), Game1.textColor * 0.95f, 0f, Vector2.Zero, memScale, SpriteEffects.None, 0.92f);
            memY += (int)sz.Y + 6;
        }
    }

    private static string LastSeenOf(CompanionStatsRecord stats)
    {
        string date = stats.LastDay > 0 ? StardewModdingAPI.Utilities.SDate.FromDaysSinceStart(stats.LastDay).ToLocaleString() : stats.LastActivityDate;
        string place = stats.LastPlace.Length > 0 ? stats.LastPlace : stats.LastLocationName;
        return string.IsNullOrWhiteSpace(place) ? date : I18n.Get("journal.last_seen", new { date, location = PlaceNames.Name(place) });
    }

    private static string ResolveLiveLocationText(JournalEntry entry)
    {
        if (NpcActionExecutor.Instance.IsManagedCompanion(entry.NpcName))
            return I18n.Get("journal.following_now");

        var loc = entry.Npc?.currentLocation;
        if (loc != null)
        {
            string locName = !string.IsNullOrWhiteSpace(loc.DisplayName) ? loc.DisplayName : (loc.Name ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(locName))
                return I18n.Get("journal.current_loc", new { location = locName });
        }

        return string.Empty;
    }

    private static void DrawStatCardIcon(SpriteBatch b, int iconKind, int x, int y)
    {
        switch (iconKind)
        {
            case 0: // Days together (heart)
                b.Draw(Game1.mouseCursors, new Rectangle(x, y + 2, 18, 16), new Rectangle(211, 428, 7, 6), Color.White);
                break;
            case 1: // Outings (clock/compass star)
                b.Draw(Game1.mouseCursors, new Rectangle(x, y, 18, 18), new Rectangle(310, 392, 16, 16), Color.White);
                break;
            case 2: // Picnics (sun/nature sparkle)
                b.Draw(Game1.mouseCursors, new Rectangle(x, y, 18, 18), new Rectangle(346, 392, 8, 8), Color.White);
                break;
            case 3: // Mine floors (Pickaxe via ItemRegistry - guaranteed sprite in SDV 1.6)
                var pickData = ItemRegistry.GetDataOrErrorItem("(T)Pickaxe");
                if (pickData != null)
                {
                    b.Draw(pickData.GetTexture(), new Rectangle(x, y, 20, 20), pickData.GetSourceRect(), Color.White);
                }
                break;
            case 4: // Farm tasks (Watering Can via ItemRegistry - guaranteed sprite in SDV 1.6)
                var canData = ItemRegistry.GetDataOrErrorItem("(T)WateringCan");
                if (canData != null)
                {
                    b.Draw(canData.GetTexture(), new Rectangle(x, y, 20, 20), canData.GetSourceRect(), Color.White);
                }
                break;
            default: // Gifts witnessed (gift/ribbon icon)
                b.Draw(Game1.mouseCursors, new Rectangle(x, y, 18, 18), new Rectangle(229, 410, 14, 14), Color.White);
                break;
        }
    }
}
