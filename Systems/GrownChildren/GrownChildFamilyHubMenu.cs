using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public enum FamilyHubTab
{
    Overview = 0,
    Savings = 1,
    Schedule = 2,
    Empire = 3
}

/// <summary>
/// v8.9.8 Interactive Family & Children QoL Hub Menu:
/// - Top multi-child selector bar supporting BOTH vanilla babies/toddlers AND promoted grown children.
/// - Vanilla child view: animated sprite, exact age/stage, growth countdown bar, and "What's Next?" guide.
/// - Grown child view with 3 tabs:
///     1) Overview & Guide (profile card, live radar + route, "What's Next?" assistant, home/work summary, quick actions).
///     2) Savings & Ledger (full golden savings card, goal bar, scrollable live transaction history).
///     3) Today's Schedule (live chronological agenda + coordination guide).
/// - 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D, strict Texture2D Dispose(), full PC / Gamepad / Android support.
/// </summary>
public sealed class GrownChildFamilyHubMenu : IClickableMenu
{
    private static readonly Rectangle UpArrowSrc = new(421, 459, 11, 12);
    private static readonly Rectangle DownArrowSrc = new(421, 472, 11, 12);
    private static readonly Rectangle LeftArrowSrc = new(352, 495, 12, 11);
    private static readonly Rectangle RightArrowSrc = new(365, 495, 12, 11);
    private static readonly Rectangle HeartFullSrc = new(211, 428, 7, 6);
    private static readonly Rectangle HeartEmptySrc = new(218, 428, 7, 6);

    private readonly Farmer _owner;
    private readonly List<FamilyChildSnapshot> _snapshots = new();
    private readonly Dictionary<string, Texture2D?> _portraitCache = new(StringComparer.OrdinalIgnoreCase);

    private int _selectedIndex;
    private FamilyHubTab _activeTab;
    private int _ledgerScrollOffset;
    private int _visibleLedgerRows = 7;
    private bool _actionDispatched;

    // Top bar rects
    private Rectangle _topStripRect;
    private Rectangle _prevChildBtn;
    private Rectangle _nextChildBtn;
    private readonly List<Rectangle> _childCardRects = new();
    // v9.0.0 2nd line of each child tab (stage subtitle, or "career (n/4)" when the subtitle does not fit at 1.0)
    private readonly List<string> _childStripSubs = new();

    // Sub-tabs bar (grown child only)
    private Rectangle _tabOverviewBtn;
    private Rectangle _tabSavingsBtn;
    private Rectangle _tabScheduleBtn;
    private Rectangle _tabEmpireBtn;
    private bool _hasAnyIndependentBranch;

    // Empire / Family Business tab layout (0 per-frame GC in draw)
    private sealed class EmpireBranchCardLayout
    {
        public int SnapshotIndex;
        public GrownChildProfile Profile = null!;
        public string TitleLine = string.Empty;
        public string MetaLine = string.Empty;
        public string ResourcesLine = string.Empty;
        public string WrappedForecast = string.Empty;
        public bool ForecastIsWarning;
        public string WrappedProduction = string.Empty;
        public string ModeBadgeLabel = string.Empty;
        public bool IsRealtimeMode;
        public bool CanMoveBuilding;
        public bool CanPromptExpansion;
        public bool IsOwnerOrSingle;
        public Rectangle CardRect;
        public Rectangle BadgeRect;
        public int RowTitleY;
        public int RowMetaY;
        public int RowResourcesY;
        public int RowForecastY;
        public int RowProductionY;
        public Rectangle BtnView;
        public Rectangle BtnTasks;
        public Rectangle BtnDonate;
        public Rectangle BtnTerritory;
        public Rectangle BtnClearMode;
        public bool ClearEntireReachableMap;
        public Rectangle BtnMove;
        /// <summary>v9.1.1 (Q01) Per-card move tooltip (names the remote map when the territory is not buildable).</summary>
        public string TipMove = string.Empty;
        public Rectangle BtnExpand;
        public Rectangle BtnManageRanch;
        public Rectangle BtnNameBranch;

        // v9.0 Next-build resource micro-bars (Gold / Wood / Stone, only the required ones), fully pre-laid-out
        public int BarCount;
        public readonly string[] BarLabels = new string[3];
        public readonly Rectangle[] BarRects = new Rectangle[3];
        public readonly Rectangle[] BarFillRects = new Rectangle[3];
        public readonly bool[] BarDone = new bool[3];
        public readonly Vector2[] BarTextPos = new Vector2[3];
        public readonly float[] BarTextScale = new float[3];
    }

    // v9.0.0 Crisp resource bars: the "current / required" label at 1.0 sits right ABOVE a clean 12 px progress bar
    private const int EmpireBarH = 12;
    private static int EmpireBarBlockH => Game1.smallFont.LineSpacing + 2 + EmpireBarH + 8;

    private Rectangle _empireHeaderRect;
    private readonly Rectangle[] _empireKpiRects = new Rectangle[4];
    private readonly string[] _empireKpiLabels = new string[4];
    private readonly string[] _empireKpiValues = new string[4];
    private readonly string[] _empireKpiTips = new string[4];
    private string _tipEngineLive = string.Empty;
    private string _tipEngineOffscreen = string.Empty;
    private string _tipBtnView = string.Empty;
    private string _tipBtnTasks = string.Empty;
    private string _tipBtnDonate = string.Empty;
    private string _lblEmpView = string.Empty;
    private string _lblEmpTasks = string.Empty;
    private string _lblEmpDonate = string.Empty;
    private string _lblEmpTerritory = string.Empty;
    private string _lblEmpClearZones = string.Empty;
    private string _lblEmpClearFullMap = string.Empty;
    private string _tipEmpClearZones = string.Empty;
    private string _tipEmpClearFullMap = string.Empty;
    private string _lblEmpMove = string.Empty;
    private string _lblEmpExpand = string.Empty;
    private string _lblEmpManageRanch = string.Empty;
    private string _lblEmpNameBranch = string.Empty;
    private string _tipBtnManageRanch = string.Empty;
    private string _tipBtnNameBranch = string.Empty;
    private string _empirePageCounter = string.Empty;
    private Rectangle _empireScrollUpBtn;
    private Rectangle _empireScrollDownBtn;
    private int _empireScrollOffset;
    private int _visibleEmpireCards = 1;
    private int _empireTotalBranches;
    private int _empireCombinedSavings;
    private int _empireCombinedEarned;
    private int _empireTotalBuildings;
    private readonly List<EmpireBranchCardLayout> _empireCards = new();

    // Body area
    private Rectangle _bodyRect;
    private Rectangle _leftPanelRect;
    private Rectangle _rightPanelRect;

    // v9.0.0 Schedule tab: clickable rows + right-hand detail card (all text pre-wrapped / pre-truncated in layout)
    private int _selectedScheduleRowIndex = -1;
    private string _scheduleRowsChildKey = string.Empty;
    private readonly List<Rectangle> _scheduleRowRects = new();
    private readonly List<string> _scheduleRowTimeText = new();
    private readonly List<string> _scheduleRowLocText = new();
    private readonly List<string> _scheduleRowActText = new();
    private int _scheduleRowH;
    private int _scheduleRowTextDy;
    private int _scheduleLocX;
    private int _scheduleActX;
    private int _scheduleHeaderY;
    private int _scheduleSeparatorY;
    private Rectangle _scheduleDetailCard;
    private Rectangle _scheduleCoordCard;
    private string _lblScheduleTitle = string.Empty;
    private string _lblScheduleDetailTitle = string.Empty;
    private string _lblCoordTitle = string.Empty;
    private string _scheduleDetailTime = string.Empty;
    private string _scheduleDetailLocWrapped = string.Empty;
    private string _scheduleDetailActWrapped = string.Empty;
    private string _scheduleDetailHintWrapped = string.Empty;
    private string _scheduleCoordWrapped = string.Empty;
    private string _scheduleCoordFull = string.Empty;
    private int _scheduleDetailTitleY;
    private int _scheduleDetailTimeY;
    private int _scheduleDetailLocY;
    private int _scheduleDetailActY;
    private int _scheduleDetailHintY;
    private int _scheduleCoordTitleY;
    private int _scheduleCoordBodyY;

    // Overview quick action buttons
    private Rectangle _actionBarRect;
    private Rectangle _btnMilestone;
    private Rectangle _btnLend;
    private Rectangle _btnZoneOrRanch;
    private Rectangle _btnTerritory;
    private Rectangle _btnMoveBuilding;
    /// <summary>v9.1.1 (Q04) "Old cottage" keep / sell button while a parked cottage still stands.</summary>
    private Rectangle _btnOldCottage;
    private string _lblOldCottage = string.Empty;
    private string _tipOldCottage = string.Empty;
    private Rectangle _btnTravel;
    private string _lblTravel = string.Empty;
    private string _tipTravel = string.Empty;
    /// <summary>The travel button is shown but cannot be used yet (the child still lives at home).</summary>
    private bool _travelLocked;
    private Rectangle _btnSwitchCareer;
    /// <summary>v9.1.1 (Q08) Non-empty i18n key while the career button is shown disabled (reason tooltip).</summary>
    private string _switchCareerLockReasonKey = string.Empty;
    private string _tipSwitchCareerLocked = string.Empty;
    private Rectangle _btnEditAppearance;
    // v9.0.1 Vanilla toddler card safety net: "grow_now" (ready) or "reactivate" (deferred); empty = no button
    private Rectangle _btnVanillaGrowth;
    private string _vanillaGrowthMode = string.Empty;
    private string _lblVanillaGrowth = string.Empty;
    private string _milestoneActionId = string.Empty;
    private string _milestoneBtnLabel = string.Empty;
    private string _zoneBtnMode = string.Empty; // "farm_zone" | "place_coop" | "place_barn"

    // Savings tab scroll buttons
    private Rectangle _scrollUpBtn;
    private Rectangle _scrollDownBtn;

    // v9.0 Quick Family Guide ("?" button + light in-menu modal, all text pre-wrapped on layout)
    private Rectangle _btnGuide;
    private bool _showQuickGuide;
    private Rectangle _guideBoxRect;
    private string _guideTitle = string.Empty;
    private string _guideBody = string.Empty;
    private float _guideBodyScale = 1f;
    private string _guideCloseHint = string.Empty;
    private string _tipGuide = string.Empty;

    // v9.0 Milestone medal showcase (Cottage, Big Cottage, Wedding, Act 3, Shed, Fish Pond) on the child card
    private const int MedalCount = 6;
    private readonly Rectangle[] _medalRects = new Rectangle[MedalCount];
    private readonly bool[] _medalDone = new bool[MedalCount];
    private readonly string[] _medalTips = new string[MedalCount];
    private readonly GrownChildUiIcon[] _medalIcons = new GrownChildUiIcon[MedalCount];
    private bool _hasMedalRow;
    private static readonly string[] MedalIconIds = { "(O)388", "(O)709", "(O)460", "(O)74", "(BC)12", "(O)128" };
    private static readonly string[] MedalI18nKeys =
    {
        "grown_child.hub.medal.cottage",
        "grown_child.hub.medal.big_cottage",
        "grown_child.hub.medal.wedding",
        "grown_child.hub.medal.act3",
        "grown_child.hub.medal.shed",
        "grown_child.hub.medal.pond"
    };

    // v9.0 Career badge (native mini-sprite next to the name / career)
    private static readonly Rectangle GenericCareerStarSrc = new(346, 400, 8, 8);
    private Rectangle _careerBadgeRect;
    private GrownChildUiIcon _careerBadgeIcon;
    private string _tipCareerBadge = string.Empty;

    // v9.0 Overview texts, labels and tooltips cached on layout (0 i18n / parseText / string allocations per frame)
    private string _ovMetaPersonality = string.Empty;
    private string _ovMetaCave = string.Empty;
    private string _ovMetaBirthday = string.Empty;
    private string _ovMetaRomance = string.Empty;
    private string _ovMetaSavings = string.Empty;
    private string _ovMetaTerritory = string.Empty;
    private string _ovStagePart = string.Empty;
    private string _ovHeaderSub = string.Empty;
    private string _ovRadarTitle = string.Empty;
    private string _ovLocLine = string.Empty;
    private string _ovActLine = string.Empty;
    private string _ovWhatsNextTitle = string.Empty;
    private string _ovWrappedGuide = string.Empty;
    private string _ovExpansionColText = string.Empty;
    private string _ovBagLine = string.Empty;
    private string _ovProdLine = string.Empty;
    private Rectangle _ovRadarRect;
    private Rectangle _ovGuideRect;
    private Rectangle _ovSummaryRect;
    private bool _ovSummaryTwoColumns;
    private string _lblTabOverview = string.Empty;
    private string _lblTabSavings = string.Empty;
    private string _lblTabSchedule = string.Empty;
    private string _lblTabEmpire = string.Empty;
    private string _lblLend = string.Empty;
    private string _lblZone = string.Empty;
    private string _lblTerritory = string.Empty;
    private string _lblMoveBuilding = string.Empty;
    private string _lblSwitchCareer = string.Empty;
    private string _lblEditAppearance = string.Empty;
    private string _tipMilestone = string.Empty;
    private string _tipLend = string.Empty;
    private string _tipZone = string.Empty;
    private string _tipTerritory = string.Empty;
    private string _tipMoveBuilding = string.Empty;
    private string _tipSwitchCareer = string.Empty;
    private string _tipEditAppearance = string.Empty;
    private string _tipEmpExpand = string.Empty;

    public GrownChildFamilyHubMenu(Farmer owner, string? initialChildKey = null, FamilyHubTab initialTab = FamilyHubTab.Overview)
    {
        _owner = owner ?? Game1.player;
        _activeTab = initialTab;

        ReloadSnapshots(initialChildKey);
        if (_activeTab == FamilyHubTab.Empire)
            AlignEmpireScrollToSelected(snapToTop: true);
        RecalculateLayout();
    }

    private void ReloadSnapshots(string? focusKey = null)
    {
        DisposeAllPortraits();
        _snapshots.Clear();
        _snapshots.AddRange(GrownChildFamilyStatusService.Instance.GetFamilySnapshots(_owner));

        foreach (var snap in _snapshots)
        {
            if (snap.IsGrown && snap.Profile != null)
            {
                if (_portraitCache.TryGetValue(snap.Key, out var existingTex))
                {
                    try { existingTex?.Dispose(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Hub] Non-critical UI step skipped: {vbEx.Message}", LogLevel.Trace); }
                }
                _portraitCache[snap.Key] = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(snap.Profile);
            }
        }

        _selectedIndex = 0;
        if (!string.IsNullOrWhiteSpace(focusKey))
        {
            int idx = _snapshots.FindIndex(s =>
                string.Equals(s.Key, focusKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.DisplayName, focusKey, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                _selectedIndex = idx;
        }

        _ledgerScrollOffset = 0;
        ResolveSelectedChildActions();
    }

    private FamilyChildSnapshot? Selected =>
        _selectedIndex >= 0 && _selectedIndex < _snapshots.Count ? _snapshots[_selectedIndex] : null;

    private void ResolveSelectedChildActions()
    {
        _milestoneActionId = string.Empty;
        _milestoneBtnLabel = string.Empty;
        _zoneBtnMode = string.Empty;
        _vanillaGrowthMode = string.Empty;
        _lblVanillaGrowth = string.Empty;

        var snap = Selected;
        if (snap != null && !snap.IsGrown && snap.VanillaChild != null
            && GrownChildRegistryService.Instance.IsSystemActive
            && _owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
        {
            if (snap.IsDeferredToday)
            {
                _vanillaGrowthMode = "reactivate";
                _lblVanillaGrowth = I18n.Get("grown_child.family_hub.btn_reactivate_growth");
            }
            else if (snap.DaysUntilGrowth <= 0 && snap.VanillaAge >= 3)
            {
                _vanillaGrowthMode = "grow_now";
                _lblVanillaGrowth = I18n.Get("grown_child.family_hub.btn_grow_now");
            }
        }

        if (snap == null || !snap.IsGrown || snap.Profile == null)
            return;

        var p = snap.Profile;
        if (GrownChildIndependenceService.CanOfferCottageTalkInHub(p, _owner))
        {
            _milestoneActionId = "cottage";
            _milestoneBtnLabel = I18n.Get("grown_child.ledger.btn.talk_cottage");
        }
        else if (GrownChildRanchService.CanOfferRanchBuildInProgressMenu(p, _owner, out string ranchKind))
        {
            _milestoneActionId = ranchKind == "Barn" ? "barn" : "coop";
            _milestoneBtnLabel = I18n.Get(ranchKind == "Barn" ? "grown_child.ledger.btn.talk_barn" : "grown_child.ledger.btn.talk_coop");
        }
        else if (GrownChildEconomyService.CanOfferBigCottageInHub(p, _owner))
        {
            _milestoneActionId = "big_cottage";
            _milestoneBtnLabel = I18n.Get("grown_child.ledger.btn.talk_big_cottage");
        }
        else if (GrownChildRanchService.CanOfferRanchUpgradeInProgressMenu(p, _owner, out string ranchUpgradeKind))
        {
            _milestoneActionId = ranchUpgradeKind switch
            {
                "BigCoop" => "upgrade_big_coop",
                "DeluxeCoop" => "upgrade_deluxe_coop",
                "BigBarn" => "upgrade_big_barn",
                "DeluxeBarn" => "upgrade_deluxe_barn",
                _ => string.Empty
            };
            string btnKey = ranchUpgradeKind switch
            {
                "BigCoop" => "grown_child.ledger.btn.upgrade_big_coop",
                "DeluxeCoop" => "grown_child.ledger.btn.upgrade_deluxe_coop",
                "BigBarn" => "grown_child.ledger.btn.upgrade_big_barn",
                "DeluxeBarn" => "grown_child.ledger.btn.upgrade_deluxe_barn",
                _ => string.Empty
            };
            if (!string.IsNullOrEmpty(btnKey))
                _milestoneBtnLabel = I18n.Get(btnKey);
        }
        else if (GrownChildMarriageService.CanOfferMarriageTalkInProgressMenu(p, _owner))
        {
            _milestoneActionId = "marriage";
            _milestoneBtnLabel = I18n.Get("grown_child.ledger.btn.talk_marriage");
        }

        bool isOwnerOrSingleplayer = p.OwnerFarmerId == _owner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer);
        if (isOwnerOrSingleplayer && p.IsIndependent)
        {
            if (p.IsFarmer)
            {
                _zoneBtnMode = "farm_zone";
            }
            else if (p.IsRancher && string.IsNullOrWhiteSpace(p.PendingRobinErrandKind))
            {
                var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
                if (terrLoc != null && terrLoc.IsBuildableLocation())
                {
                    var ownedCoop = GrownChildRanchService.FindOwnedCoop(p);
                    if (ownedCoop == null && !p.CoopRequested)
                        _zoneBtnMode = "place_coop";
                    else if (ownedCoop != null && ownedCoop.daysOfConstructionLeft.Value <= 0
                        && GrownChildRanchService.FindOwnedBarn(p) == null && !p.BarnRequested)
                        _zoneBtnMode = "place_barn";
                }
            }
        }
    }

    private void RecalculateLayout()
    {
        using var compactLines = CompactLines.Begin();

        // Real uiViewport (Android / narrow screens / high uiScale): no hard 640 px minimum. The menu plus its
        // close button (which overhangs 22 px right and 20 px up) always stays inside an 8 px notch-safe margin.
        const int SafeMargin = 8;
        const int CloseOverhangX = 22;
        const int CloseOverhangY = 20;
        int vw = Math.Max(1, Game1.uiViewport.Width);
        int vh = Math.Max(1, Game1.uiViewport.Height);
        int availW = Math.Max(160, vw - SafeMargin * 2 - CloseOverhangX);
        int availH = Math.Max(160, vh - SafeMargin * 2 - CloseOverhangY);
        // v9.0.0 Crisp typography: roomier window on PC / Deck so every line fits at a sharp 1.0 scale;
        // narrow (< 640 px) viewports keep filling the safe area exactly as before.
        width = vw >= 640 ? Math.Min(1220, Math.Min(availW, vw - 48)) : availW;
        height = vh >= 640 ? Math.Min(800, Math.Min(availH, vh - 64)) : Math.Min(800, availH);
        xPositionOnScreen = Math.Clamp((vw - width) / 2, SafeMargin, Math.Max(SafeMargin, vw - SafeMargin - CloseOverhangX - width));
        yPositionOnScreen = Math.Clamp((vh - height) / 2, SafeMargin + CloseOverhangY, Math.Max(SafeMargin + CloseOverhangY, vh - SafeMargin - height));

        initializeUpperRightCloseButton();
        if (upperRightCloseButton != null)
        {
            upperRightCloseButton.bounds = new Rectangle(xPositionOnScreen + width - 26, yPositionOnScreen - CloseOverhangY, 48, 48);
        }

        CacheStaticHubTexts();

        int pad = 20;
        int innerW = width - pad * 2;
        bool compact = height < 560;

        // Top Child Selector Strip (positioned cleanly below upperRightCloseButton so zero overlap occurs)
        // Child tabs: name + career / stage lines at a crisp 1.0 scale, both inside the tab's own frame. On low
        // screens the tab keeps a single line, because the card underneath already tells the career and the stage.
        int stripLines = compact ? 1 : 2;
        int stripH = Game1.smallFont.LineSpacing * stripLines + 2 * (stripLines - 1) + FrameThickness * 2 + 12;
        _topStripRect = new Rectangle(xPositionOnScreen + pad, yPositionOnScreen + 24, innerW, stripH);

        _childCardRects.Clear();
        if (_snapshots.Count >= 2)
        {
            int arrowY = _topStripRect.Y + (stripH - 36) / 2;
            _prevChildBtn = new Rectangle(_topStripRect.X + 8, arrowY, 36, 36);
            _nextChildBtn = new Rectangle(_topStripRect.Right - 44, arrowY, 36, 36);

            int cardsX = _prevChildBtn.Right + 8;
            int cardsAvailW = Math.Max(160, _nextChildBtn.X - 8 - cardsX);
            int cardGap = 8;
            int maxCards = Math.Min(_snapshots.Count, 4);
            int windowStart = Math.Clamp(_selectedIndex - maxCards + 1, 0, Math.Max(0, _snapshots.Count - maxCards));
            int maxCardCap = maxCards <= 2 ? 350 : 280;
            int cardW = Math.Min(maxCardCap, (cardsAvailW - cardGap * (maxCards - 1)) / Math.Max(1, maxCards));
            for (int i = 0; i < _snapshots.Count; i++)
            {
                if (i >= windowStart && i < windowStart + maxCards)
                {
                    int slot = i - windowStart;
                    _childCardRects.Add(new Rectangle(cardsX + slot * (cardW + cardGap), _topStripRect.Y + 6, cardW, stripH - 12));
                }
                else
                {
                    _childCardRects.Add(Rectangle.Empty);
                }
            }
        }
        else
        {
            _prevChildBtn = Rectangle.Empty;
            _nextChildBtn = Rectangle.Empty;
            if (_snapshots.Count == 1)
            {
                int cardW = Math.Min(420, innerW - 24);
                _childCardRects.Add(new Rectangle(_topStripRect.X + 12, _topStripRect.Y + 6, cardW, stripH - 12));
            }
        }

        // v9.0.0 Resolve each tab's 2nd line once per layout (never per frame): full stage subtitle when it fits at 1.0,
        // otherwise the compact "career (n/4)" form; the draw call still truncates cleanly with "..." if needed.
        _childStripSubs.Clear();
        for (int i = 0; i < _snapshots.Count; i++)
        {
            var s = _snapshots[i];
            Rectangle card = i < _childCardRects.Count ? _childCardRects[i] : Rectangle.Empty;
            string sub = s.StageSubtitle ?? string.Empty;
            if (card != Rectangle.Empty && s.IsGrown && s.Profile != null)
            {
                int thumb = Math.Min(48, card.Height - 12);
                float subMaxW = Math.Max(60f, card.Width - thumb - 30f);
                if (Game1.smallFont.MeasureString(sub).X > subMaxW)
                    sub = CompactStageSubtitle(s);
            }
            _childStripSubs.Add(sub);
        }

        // Sub-tabs row (for grown child)
        _hasAnyIndependentBranch = _snapshots.Any(s => s.IsGrown && s.Profile?.IsIndependent == true);
        if (!_hasAnyIndependentBranch && _activeTab == FamilyHubTab.Empire)
            _activeTab = FamilyHubTab.Overview;

        int curY = _topStripRect.Bottom + 8;
        if (Selected?.IsGrown == true)
        {
            int tabH = compact ? 44 : 48;
            int tabGap = 8;
            int tabCount = _hasAnyIndependentBranch ? 4 : 3;
            int tabW = Math.Min(290, (innerW - tabGap * (tabCount - 1)) / tabCount);
            _tabOverviewBtn = new Rectangle(xPositionOnScreen + pad, curY, tabW, tabH);
            _tabSavingsBtn = new Rectangle(_tabOverviewBtn.Right + tabGap, curY, tabW, tabH);
            _tabScheduleBtn = new Rectangle(_tabSavingsBtn.Right + tabGap, curY, tabW, tabH);
            _tabEmpireBtn = _hasAnyIndependentBranch
                ? new Rectangle(_tabScheduleBtn.Right + tabGap, curY, tabW, tabH)
                : Rectangle.Empty;
            curY = _tabOverviewBtn.Bottom + 8;
        }
        else
        {
            _tabOverviewBtn = Rectangle.Empty;
            _tabSavingsBtn = Rectangle.Empty;
            _tabScheduleBtn = Rectangle.Empty;
            _tabEmpireBtn = Rectangle.Empty;
        }

        int bodyH = Math.Max(Math.Min(220, height / 2), yPositionOnScreen + height - curY - 16);
        _bodyRect = new Rectangle(xPositionOnScreen + pad, curY, innerW, bodyH);

        // Two-column split inside body
        int colGap = 12;
        int leftW = _activeTab == FamilyHubTab.Overview
            ? Math.Clamp((int)(innerW * 0.38f), 300, 450)
            : (_activeTab == FamilyHubTab.Savings
                ? Math.Clamp((int)(innerW * 0.45f), 260, 520)
                : Math.Clamp((int)(innerW * 0.62f), 320, 640));
        // Narrow viewports: shrink both columns proportionally instead of overflowing the panel
        if (leftW + colGap + 220 > innerW)
            leftW = Math.Max(120, (innerW - colGap) / 2);
        int rightW = Math.Max(120, innerW - leftW - colGap);

        // Pre-compute Overview quick-action buttons so actionBarH adapts cleanly to 1 row (1-4 buttons) or 2 rows (5-7 buttons)
        _btnMilestone = Rectangle.Empty;
        _btnLend = Rectangle.Empty;
        _btnZoneOrRanch = Rectangle.Empty;
        _btnTerritory = Rectangle.Empty;
        _btnMoveBuilding = Rectangle.Empty;
        _btnOldCottage = Rectangle.Empty;
        _tipOldCottage = string.Empty;
        _btnTravel = Rectangle.Empty;
        _btnSwitchCareer = Rectangle.Empty;
        _btnEditAppearance = Rectangle.Empty;
        _btnVanillaGrowth = Rectangle.Empty;
        _switchCareerLockReasonKey = string.Empty;
        _tipSwitchCareerLocked = string.Empty;

        var activeBtns = new List<string>(7);
        if (Selected?.IsGrown == false && !string.IsNullOrEmpty(_vanillaGrowthMode))
            activeBtns.Add("vanilla_growth");
        if (Selected?.IsGrown == true && _activeTab == FamilyHubTab.Overview && Selected.Profile != null)
        {
            var p = Selected.Profile;
            bool isOwnerOrSingle = p.OwnerFarmerId == _owner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer);
            bool canLend = isOwnerOrSingle
                && p.IsIndependent
                && p.SavingsGold < GrownChildEconomyService.ParentLoanAmountGold
                && p.LoanOwedToParentGold == 0
                && !GrownChildRegistryService.Instance.HasBlockingMilestonePending(p);
            bool canDefineTerritory = isOwnerOrSingle && p.IsIndependent;
            bool canMoveBuilding = isOwnerOrSingle
                && p.IsIndependent
                && GrownChildEstateBuilderService.HasAnyMovableOwnedBuilding(p);
            // v9.1.1 (Q01): tooltip names the remote map (e.g. the Farm) when the territory does not allow buildings
            if (canMoveBuilding)
                _tipMoveBuilding = GrownChildEstateBuilderService.ResolveMoveBuildingTooltip(p);
            // v9.1.1 (Q04): the parked old cottage can be kept / sold at any time (not only right after the move)
            bool canOldCottage = false;
            string parkedCottage = p.Territory?.ParkedCottageIndoorsName ?? string.Empty;
            if (isOwnerOrSingle && p.IsIndependent && p.Territory?.UsesExistingHouse == true && !string.IsNullOrWhiteSpace(parkedCottage))
            {
                var parkedBldg = GrownChildIndependenceService.FindCottageByIndoorsName(parkedCottage, out GameLocation? parkedLoc);
                if (parkedBldg != null && parkedLoc != null)
                {
                    canOldCottage = true;
                    _tipOldCottage = I18n.Get("grown_child.hub.tip.btn_old_cottage", new
                    {
                        childName = p.DisplayName,
                        location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(parkedLoc, parkedLoc.NameOrUniqueName)
                    });
                }
            }
            // v9.1.1 (Q08): never hide the career button silently; show it disabled with the reason as tooltip
            bool robinBusy = !string.IsNullOrWhiteSpace(p.PendingRobinErrandKind);
            bool ranchLocked = p.IsIndependent && !GrownChildCareerRegistry.Resolve(p).CanSwitchAwayFromCareer(p);
            bool canSwitchCareer = isOwnerOrSingle;
            _switchCareerLockReasonKey = !isOwnerOrSingle
                ? string.Empty
                : ranchLocked
                    ? "grown_child.hub.tip.btn_career_locked_ranch"
                    : robinBusy ? "grown_child.hub.tip.btn_career_locked_robin" : string.Empty;
            _tipSwitchCareerLocked = string.IsNullOrEmpty(_switchCareerLockReasonKey)
                ? string.Empty
                : I18n.Get(_switchCareerLockReasonKey, new { childName = p.DisplayName });

            if (!string.IsNullOrEmpty(_milestoneActionId)) activeBtns.Add("milestone");
            if (canLend) activeBtns.Add("lend");
            if (!string.IsNullOrEmpty(_zoneBtnMode)) activeBtns.Add("zone");
            if (canDefineTerritory) activeBtns.Add("territory");
            if (canMoveBuilding) activeBtns.Add("move_building");
            if (canOldCottage) activeBtns.Add("old_cottage");
            // The travel button is never hidden in silence from the parent: while the child still lives at home it shows
            // greyed out, and its tooltip says what is missing.
            bool canTravel = GrownChildTravelService.Instance.CanOpenMenuFor(p);
            _travelLocked = !canTravel && isOwnerOrSingle && !p.IsIndependent;
            if (canTravel || _travelLocked)
            {
                activeBtns.Add("travel");
                _tipTravel = I18n.Get(_travelLocked ? "grown_child.travel.btn_tip_home" : "grown_child.travel.btn_tip", new { childName = p.DisplayName });
            }
            if (canSwitchCareer) activeBtns.Add("career");
            if (isOwnerOrSingle) activeBtns.Add("edit");
        }

        // v9.0.0 Crisp typography: a single row only while every label fits at 1.0; otherwise 2 clean rows
        bool twoActionRows = activeBtns.Count >= 5
            || (activeBtns.Count >= 3 && ActionRowNeed(activeBtns, 0, activeBtns.Count) > innerW);
        int actionBtnRowH = compact ? 44 : 46;
        int actionRowGap = 6;
        int actionBarH = activeBtns.Count == 0
            ? 0
            : (twoActionRows ? (actionBtnRowH * 2 + actionRowGap) : (compact ? 44 : 48));
        int colsH = actionBarH > 0 ? Math.Max(160, bodyH - actionBarH - 8) : bodyH;

        _leftPanelRect = new Rectangle(_bodyRect.X, _bodyRect.Y, leftW, colsH);
        _rightPanelRect = new Rectangle(_leftPanelRect.Right + colGap, _bodyRect.Y, rightW, colsH);

        if (actionBarH > 0 && activeBtns.Count > 0)
        {
            _actionBarRect = new Rectangle(_bodyRect.X, _leftPanelRect.Bottom + 8, innerW, actionBarH);
            if (!twoActionRows)
            {
                LayoutActionRow(activeBtns, 0, activeBtns.Count, _actionBarRect.Y, actionBarH);
            }
            else
            {
                // 3->2+1, 4->2+2, 5->3+2, 6->3+3, 7->4+3; an odd count may put the extra button below when it fits better there
                int topCount = Math.Max(1, (activeBtns.Count + 1) / 2);
                int fewerOnTop = activeBtns.Count - topCount;
                if (fewerOnTop >= 1 && fewerOnTop < topCount
                    && Math.Max(ActionRowNeed(activeBtns, 0, fewerOnTop), ActionRowNeed(activeBtns, fewerOnTop, topCount))
                        < Math.Max(ActionRowNeed(activeBtns, 0, topCount), ActionRowNeed(activeBtns, topCount, fewerOnTop))
                    && ActionRowNeed(activeBtns, 0, topCount) > innerW)
                    topCount = fewerOnTop;
                LayoutActionRow(activeBtns, 0, topCount, _actionBarRect.Y, actionBtnRowH);
                LayoutActionRow(activeBtns, topCount, activeBtns.Count - topCount, _actionBarRect.Y + actionBtnRowH + actionRowGap, actionBtnRowH);
            }
        }
        else
        {
            _actionBarRect = Rectangle.Empty;
        }

        // Savings tab scroll buttons (leave room for header + summary bar)
        string ledgerSummary = _activeTab == FamilyHubTab.Savings && Selected?.Profile != null
            ? BuildLedgerSummary(Selected.Profile)
            : string.Empty;
        int listH = Math.Max(140, _rightPanelRect.Bottom - FrameThickness - LedgerListTop(ledgerSummary));
        _visibleLedgerRows = Math.Clamp(listH / 40, 4, 9);
        _scrollUpBtn = new Rectangle(_rightPanelRect.Right - 42, _rightPanelRect.Y + 10, 34, 34);
        _scrollDownBtn = new Rectangle(_rightPanelRect.Right - 42, _rightPanelRect.Bottom - 44, 34, 34);

        RebuildEmpireTabLayout(compact);
        LayoutScheduleTab();
        LayoutOverviewExtras();
        LayoutQuickGuide();
        BuildGamepadComponents();
    }

    /// <summary>Thickness of the game's wooden frame at scale 1: text has to stay inside it.</summary>
    private const int FrameThickness = 12;

    /// <summary>
    /// The Korean fonts ask for 44 and 58 px per line although their letters only take 35 and 45, and this board would
    /// lose a third of its rows to that air. The spacing is tightened only while the board measures or draws itself,
    /// and handed back untouched.
    /// </summary>
    private readonly struct CompactLines : IDisposable
    {
        private readonly int _small;
        private readonly int _dialogue;

        private CompactLines(int small, int dialogue)
        {
            _small = small;
            _dialogue = dialogue;
        }

        public static CompactLines Begin()
        {
            var original = new CompactLines(Game1.smallFont.LineSpacing, Game1.dialogueFont.LineSpacing);
            if (IsKorean)
            {
                Game1.smallFont.LineSpacing = Math.Min(original._small, 36);
                Game1.dialogueFont.LineSpacing = Math.Min(original._dialogue, 48);
            }
            return original;
        }

        public void Dispose()
        {
            if (!IsKorean)
                return;
            Game1.smallFont.LineSpacing = _small;
            Game1.dialogueFont.LineSpacing = _dialogue;
        }
    }

    private static bool IsKorean => LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ko;

    private const int ActionButtonGap = 8;

    private int ActionButtonNeed(string key)
    {
        return (int)Math.Ceiling(Game1.smallFont.MeasureString(GetOverviewActionLabel(key)).X) + 32;
    }

    /// <summary>Width a row of quick-action buttons needs to show every label at full size.</summary>
    private int ActionRowNeed(List<string> keys, int from, int count)
    {
        int need = ActionButtonGap * Math.Max(0, count - 1);
        for (int i = from; i < from + count; i++)
            need += ActionButtonNeed(keys[i]);
        return need;
    }

    /// <summary>
    /// Lays out one row of quick-action buttons across the whole bar: all alike while every label fits, otherwise
    /// each one as wide as its label asks for, so the short labels lend their spare room to the long ones.
    /// </summary>
    private void LayoutActionRow(List<string> keys, int from, int count, int y, int h)
    {
        if (count <= 0)
            return;

        int avail = _actionBarRect.Width - ActionButtonGap * (count - 1);
        int equal = avail / count;
        int total = 0;
        bool allFitAlike = true;
        for (int i = from; i < from + count; i++)
        {
            int need = ActionButtonNeed(keys[i]);
            total += need;
            allFitAlike &= need <= equal;
        }

        int x = _actionBarRect.X;
        for (int i = 0; i < count; i++)
        {
            int need = ActionButtonNeed(keys[from + i]);
            int w = allFitAlike
                ? equal
                : (total <= avail ? need + (avail - total) / count : (int)(need * (avail / (float)total)));
            if (i == count - 1)
                w = _actionBarRect.Right - x;
            AssignOverviewActionButtonRect(keys[from + i], new Rectangle(x, y, w, h));
            x += w + ActionButtonGap;
        }
    }

    /// <summary>"Savings | Earned | Loan" line of the history, folded when the column is too narrow for it.</summary>
    private string BuildLedgerSummary(GrownChildProfile profile)
    {
        string loanText = profile.LoanOwedToParentGold > 0
            ? $"{profile.LoanOwedToParentGold:N0}g"
            : I18n.Get("grown_child.qol.savings.loan_none");
        return FoldAtBars(I18n.Get("grown_child.qol.savings.summary_bar", new
        {
            savings = profile.SavingsGold.ToString("N0"),
            earned = profile.TotalGoldEarned.ToString("N0"),
            loan = loanText
        }), Math.Max(160f, _rightPanelRect.Width - 64f));
    }

    /// <summary>First row of the savings history, under its title, the summary and the separator.</summary>
    private int LedgerListTop(string foldedSummary)
    {
        return _rightPanelRect.Y + FrameThickness + 2 + Game1.smallFont.LineSpacing * (1 + CountLines(foldedSummary)) + 14;
    }

    private static readonly Dictionary<(string Text, int Width), string> _foldCache = new();

    /// <summary>
    /// "A: 1 | B: 2 | C: 3" just as it is when it fits; otherwise the same pieces folded at the bars, as many per
    /// line as fit ("Name (detail)" folds before its parenthesis). Cached: no work per frame.
    /// </summary>
    private static string FoldAtBars(string? text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        if (text.IndexOf('|') < 0)
        {
            int paren = text.LastIndexOf(" (", StringComparison.Ordinal);
            return paren > 0 && text.IndexOf('\n') < 0 && Game1.smallFont.MeasureString(text).X > maxWidth
                ? string.Concat(text.AsSpan(0, paren), "\n", text.AsSpan(paren + 1))
                : text;
        }
        var key = (text, (int)maxWidth);
        if (_foldCache.TryGetValue(key, out string? cached))
            return cached;

        string result = text;
        if (Game1.smallFont.MeasureString(text).X > maxWidth)
        {
            var folded = new System.Text.StringBuilder(text.Length);
            string line = string.Empty;
            foreach (string raw in text.Split('|'))
            {
                string piece = raw.Trim();
                if (piece.Length == 0)
                    continue;
                string joined = line.Length == 0 ? piece : line + " | " + piece;
                if (line.Length > 0 && Game1.smallFont.MeasureString(joined).X > maxWidth)
                {
                    folded.Append(line).Append('\n');
                    joined = piece;
                }
                line = joined;
            }
            result = folded.Append(line).ToString();
        }

        if (_foldCache.Count >= TextCacheLimit)
            _foldCache.Clear();
        _foldCache[key] = result;
        return result;
    }

    private static int CountLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;
        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                lines++;
        }
        return lines;
    }

    /// <summary>Short "career (n/4)" form for places where the full stage subtitle does not fit.</summary>
    private static string CompactStageSubtitle(FamilyChildSnapshot snap)
    {
        return snap.Profile == null
            ? snap.StageSubtitle ?? string.Empty
            : $"{snap.CareerDisplay} ({Math.Clamp(snap.Profile.GrowthStage, 1, 4)}/4)";
    }

    /// <summary>v9.0 Tab labels, quick-action labels and tooltips resolved once per layout (never per frame).</summary>
    private void CacheStaticHubTexts()
    {
        _lblTabOverview = I18n.Get("grown_child.family_hub.tab.overview");
        _lblTabSavings = I18n.Get("grown_child.family_hub.tab.savings");
        _lblTabSchedule = I18n.Get("grown_child.family_hub.tab.schedule");
        _lblTabEmpire = I18n.Get("grown_child.family_hub.tab.empire");
        _lblLend = I18n.Get("grown_child.ledger.btn.lend_1000");
        _lblZone = I18n.Get(_zoneBtnMode switch
        {
            "place_coop" => "grown_child.ranch_place.btn_pick_coop",
            "place_barn" => "grown_child.ranch_place.btn_pick_barn",
            _ => "grown_child.farm_zone.btn_pick"
        });
        _lblTerritory = I18n.Get("grown_child.territory.btn_define");
        _lblMoveBuilding = I18n.Get("grown_child.estate.btn_move_building");
        _lblOldCottage = I18n.Get("grown_child.hub.btn_old_cottage");
        _lblTravel = I18n.Get("grown_child.travel.btn");
        _lblSwitchCareer = I18n.Get("grown_child.family_hub.btn_switch_career");
        _lblEditAppearance = I18n.Get("grown_child.ledger.btn.edit_appearance");
        _tipMilestone = I18n.Get("grown_child.hub.tip.btn_milestone");
        _tipLend = I18n.Get("grown_child.hub.tip.btn_lend");
        _tipZone = I18n.Get("grown_child.hub.tip.btn_zone");
        _tipTerritory = I18n.Get("grown_child.hub.tip.btn_territory");
        _tipMoveBuilding = I18n.Get("grown_child.hub.tip.btn_move");
        _tipSwitchCareer = I18n.Get("grown_child.hub.tip.btn_career");
        _tipEditAppearance = I18n.Get("grown_child.hub.tip.btn_edit");
        _tipEmpExpand = I18n.Get("grown_child.hub.tip.btn_expand");
        _tipGuide = I18n.Get("grown_child.hub.quick_guide.tip");
    }

    /// <summary>
    /// v9.0 Overview extras for the selected grown child, laid out once: milestone medal row (with tooltips), career
    /// badge, and every Overview text line (meta rows, radar, wrapped "What's Next?" guide, summary rows).
    /// Mirrors the coordinates used by <see cref="DrawGrownOverviewTab"/>.
    /// </summary>
    private void LayoutOverviewExtras()
    {
        _hasMedalRow = false;
        _careerBadgeRect = Rectangle.Empty;
        _careerBadgeIcon = default;
        _tipCareerBadge = string.Empty;
        for (int i = 0; i < MedalCount; i++)
        {
            _medalRects[i] = Rectangle.Empty;
            _medalDone[i] = false;
            _medalTips[i] = string.Empty;
        }

        var snap = Selected;
        if (snap == null || !snap.IsGrown || snap.Profile == null || _activeTab != FamilyHubTab.Overview)
            return;
        var p = snap.Profile;

        // Career badge: native mini-sprite on the portrait corner (positive career identity, generic star for future careers)
        int lx = _leftPanelRect.X + 16;
        int ly = _leftPanelRect.Y + 14;
        Rectangle pFrame = new(lx, ly, 76, 76);
        _careerBadgeRect = new Rectangle(pFrame.Right - 24, pFrame.Bottom - 24, 30, 30);
        _careerBadgeIcon = p.IsFarmer
            ? GrownChildUiIcon.FromItem("(O)24")
            : (p.IsRancher
                ? GrownChildUiIcon.FromItem("(O)176")
                : (p.IsFisher ? GrownChildUiIcon.FromItem("(O)131") : GrownChildUiIcon.FromCursors(GenericCareerStarSrc)));
        _tipCareerBadge = I18n.Get("grown_child.hub.tip.career_badge", new { career = snap.CareerDisplay });

        // Milestone medals: Cottage, Big Cottage, Wedding, Act 3, Shed, Fish Pond
        bool hasShed = false;
        bool hasPond = false;
        if (p.IsIndependent)
        {
            var owned = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(p, out _);
            for (int i = 0; i < owned.Count; i++)
            {
                var bld = owned[i];
                if (bld == null || bld.daysOfConstructionLeft.Value > 0)
                    continue;
                string type = bld.buildingType.Value ?? string.Empty;
                if (string.Equals(type, "Shed", StringComparison.OrdinalIgnoreCase) || string.Equals(type, "Big Shed", StringComparison.OrdinalIgnoreCase))
                    hasShed = true;
                if (bld is StardewValley.Buildings.FishPond || string.Equals(type, "Fish Pond", StringComparison.OrdinalIgnoreCase))
                    hasPond = true;
            }
        }
        _medalDone[0] = p.IsIndependent;
        _medalDone[1] = p.BigCottageUpgraded;
        _medalDone[2] = p.IsMarried;
        _medalDone[3] = p.IsExpansionActive;
        _medalDone[4] = hasShed;
        _medalDone[5] = hasPond;

        string doneTag = I18n.Get("grown_child.hub.medal.done");
        string pendingTag = I18n.Get("grown_child.hub.medal.pending");
        for (int i = 0; i < MedalCount; i++)
        {
            if (!_medalIcons[i].IsValid)
                _medalIcons[i] = GrownChildUiIcon.FromItem(MedalIconIds[i]);
            _medalTips[i] = $"{I18n.Get(MedalI18nKeys[i], new { childName = snap.DisplayName })}\n{(_medalDone[i] ? doneTag : pendingTag)}";
        }

        int heartY = pFrame.Bottom + 10;
        int medalY = heartY + 24;
        const int MedalGap = 6;
        int medalSize = Math.Clamp((_leftPanelRect.Width - 32 - MedalGap * (MedalCount - 1)) / MedalCount, 18, 30);
        // Only when at least 4 crisp 1.0 meta rows still fit underneath; otherwise the card keeps its previous layout
        if (medalY + medalSize + 8 + 4 * (Game1.smallFont.LineSpacing + 1) <= _leftPanelRect.Bottom)
        {
            _hasMedalRow = true;
            for (int i = 0; i < MedalCount; i++)
                _medalRects[i] = new Rectangle(lx + i * (medalSize + MedalGap), medalY, medalSize, medalSize);
        }

        // Overview text lines (previously resolved every frame)
        _ovStagePart = ExtractStagePart(snap.StageSubtitle, p.GrowthStage);
        // Same rule as the tabs: the full stage subtitle next to the portrait, or its short form when it does not fit
        string fullSubtitle = snap.StageSubtitle ?? string.Empty;
        _ovHeaderSub = Game1.smallFont.MeasureString(fullSubtitle).X <= _leftPanelRect.Right - 14 - (pFrame.Right + 12)
            ? fullSubtitle
            : CompactStageSubtitle(snap);
        _ovMetaPersonality = I18n.Get("grown_child.family_hub.meta.personality", new { val = snap.PersonalityDisplay });
        _ovMetaCave = I18n.Get("grown_child.family_hub.meta.cave", new { val = snap.CaveStyleDisplay });
        _ovMetaBirthday = I18n.Get("grown_child.family_hub.meta.birthday", new { val = snap.BirthdayText });
        _ovMetaRomance = I18n.Get("grown_child.family_hub.meta.romance", new { val = snap.RomanceDisplay });
        _ovMetaSavings = I18n.Get("grown_child.family_hub.meta.savings", new { gold = p.SavingsGold.ToString("N0") });
        _ovMetaTerritory = string.Empty;
        if (p.IsIndependent)
        {
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
            string terrName = !string.IsNullOrWhiteSpace(terrLoc?.DisplayName) ? terrLoc.DisplayName : p.EffectiveTerritoryLocationName;
            _ovMetaTerritory = I18n.Get("grown_child.territory.hub_meta", new { location = terrName });
        }

        _ovRadarTitle = I18n.Get("grown_child.family_hub.radar_title");
        _ovLocLine = I18n.Get("grown_child.family_hub.radar_location", new
        {
            loc = snap.LocationDisplay,
            x = snap.TileCoords.X.ToString(),
            y = snap.TileCoords.Y.ToString()
        });
        _ovActLine = !string.IsNullOrWhiteSpace(snap.LiveRouteSummary)
            ? snap.LiveRouteSummary
            : (string.IsNullOrWhiteSpace(snap.LiveRouteText)
                ? snap.LiveActivityText
                : $"{snap.LiveActivityText} ({snap.LiveRouteText})");
        _ovWhatsNextTitle = I18n.Get("grown_child.family_hub.whats_next_title");
        int guideW = (int)Math.Max(140f, _rightPanelRect.Width - 28f);
        _ovWrappedGuide = Game1.parseText(snap.NextStepGuidance ?? string.Empty, Game1.smallFont, guideW);

        _ovExpansionColText = string.Empty;
        if (p.IsIndependent)
        {
            if (p.IsExpansionActive)
            {
                _ovExpansionColText = I18n.Get("grown_child.empire.status_active");
            }
            else
            {
                int daysInd = p.IndependentOnTotalDay > 0
                    ? Math.Min(GrownChildExpansionService.RequiredDaysIndependentForExpansion, Math.Max(0, Game1.Date.TotalDays - p.IndependentOnTotalDay))
                    : 0;
                _ovExpansionColText = I18n.Get("grown_child.qol.live.expansion_countdown", new { days = daysInd.ToString() });
            }
        }
        _ovBagLine = !string.IsNullOrWhiteSpace(snap.BackpackOverviewLine)
            ? snap.BackpackOverviewLine
            : I18n.Get("grown_child.backpack.empty");
        _ovProdLine = string.Empty;
        if (p.IsIndependent && (snap.CropsPlanted > 0 || snap.MachinesWorking > 0 || snap.MachinesReady > 0 || snap.ForestryTodayCount > 0))
        {
            _ovProdLine = I18n.Get("grown_child.qol.live.prod_line", new
            {
                planted = snap.CropsPlanted.ToString(),
                ready = snap.CropsReady.ToString(),
                working = snap.MachinesWorking.ToString(),
                mReady = snap.MachinesReady.ToString(),
                forestry = snap.ForestryTodayCount.ToString(),
                cap = GrownChildTerritoryWorkDirector.MaxDailyForestryGathers.ToString()
            });
        }

        LayoutOverviewCards(snap);
    }

    /// <summary>
    /// Right column of the Overview tab: the radar (3 rows), then the guide with every line it needs, then the home and
    /// work summary with the room that is left. On low screens the summary is the one that gives way, never the guide:
    /// the Savings tab shows those same rows.
    /// </summary>
    private void LayoutOverviewCards(FamilyChildSnapshot snap)
    {
        const int CardGap = 8;
        int lineH = Game1.smallFont.LineSpacing;
        int rowStep = lineH + 4;
        int radarH = lineH * 3 + 22;
        int rest = _rightPanelRect.Height - radarH - CardGap;

        // Two columns only while both fit at 1.0 with clear space between them (measured here, never per frame)
        float rowW = Math.Max(140f, _rightPanelRect.Width - 28f);
        float colW = SummaryColumnWidth(rowW);
        _ovSummaryTwoColumns = rowW >= 340f
            && Game1.smallFont.MeasureString(snap.HomeSummaryText).X <= colW
            && Game1.smallFont.MeasureString(snap.DecorSummaryText).X <= colW
            && Game1.smallFont.MeasureString(snap.WorkSummaryText).X <= colW
            && Game1.smallFont.MeasureString(_ovExpansionColText).X <= colW;
        int rows = _ovSummaryTwoColumns
            ? 2 + (string.IsNullOrEmpty(_ovBagLine) ? 0 : 1) + (string.IsNullOrEmpty(_ovProdLine) ? 0 : 1)
            : 3 + (string.IsNullOrEmpty(_ovBagLine) ? 0 : 1) + (string.IsNullOrEmpty(_ovExpansionColText) ? 0 : 1) + (string.IsNullOrEmpty(_ovProdLine) ? 0 : 1);

        int guideNeed = GuideTextTop + lineH * Math.Max(1, CountLines(_ovWrappedGuide)) + FrameThickness;
        int guideMin = Math.Min(guideNeed, GuideTextTop + lineH * 2 + FrameThickness);
        int summaryNeed = 16 + rowStep * rows;
        int summaryMin = 16 + rowStep * 2;

        int guideH = rest;
        int summaryH = 0;
        if (rest - CardGap - summaryMin >= guideMin)
        {
            int spare = rest - CardGap - guideNeed - summaryNeed;
            guideH = spare >= 0
                ? guideNeed + spare / 2
                : Math.Min(guideNeed, rest - CardGap - summaryMin);
            summaryH = rest - CardGap - guideH;
        }

        _ovRadarRect = new Rectangle(_rightPanelRect.X, _rightPanelRect.Y, _rightPanelRect.Width, radarH);
        _ovGuideRect = new Rectangle(_rightPanelRect.X, _ovRadarRect.Bottom + CardGap, _rightPanelRect.Width, guideH);
        _ovSummaryRect = summaryH > 0
            ? new Rectangle(_rightPanelRect.X, _ovGuideRect.Bottom + CardGap, _rightPanelRect.Width, summaryH)
            : Rectangle.Empty;
    }

    /// <summary>Where the guide's text starts inside its card, under the title.</summary>
    private static int GuideTextTop => CardTextTop + 2 + Game1.smallFont.LineSpacing;

    /// <summary>
    /// First line of a card. The Western fonts leave some air above their letters; the Chinese, Japanese and Korean
    /// ones do not, and need to start lower to stay clear of the frame.
    /// </summary>
    private static int CardTextTop => LocalizedContentManager.CurrentLanguageCode
        is LocalizedContentManager.LanguageCode.zh or LocalizedContentManager.LanguageCode.ja or LocalizedContentManager.LanguageCode.ko
            ? FrameThickness
            : FrameThickness - 4;

    private const int SummaryColumnGap = 24;

    private static float SummaryColumnWidth(float rowWidth) => (rowWidth - SummaryColumnGap) / 2f - 4f;

    /// <summary>
    /// v9.0 Quick Family Guide modal: 4 short localized points pre-wrapped (each paragraph separately) and, on very
    /// short viewports, pre-scaled / pre-trimmed here so the draw call only blits cached strings.
    /// </summary>
    private void LayoutQuickGuide()
    {
        _btnGuide = new Rectangle(xPositionOnScreen + width - 78, yPositionOnScreen - 14, 40, 40);
        _guideTitle = I18n.Get("grown_child.hub.quick_guide.title");
        _guideCloseHint = I18n.Get("grown_child.hub.quick_guide.close");

        // v9.0.0 Crisp typography: wider modal, body pre-wrapped at 1.0 (overflowing lines end in "...", never shrunk)
        int boxW = Math.Max(200, Math.Min(860, width - 32));
        int textW = Math.Max(120, boxW - 56);
        string raw = I18n.Get("grown_child.hub.quick_guide");
        string[] paragraphs = raw.Replace("\r", string.Empty).Split('\n');
        var wrappedParts = new List<string>(paragraphs.Length);
        for (int i = 0; i < paragraphs.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(paragraphs[i]))
                wrappedParts.Add(Game1.parseText(paragraphs[i].Trim(), Game1.smallFont, textW));
        }
        string body = string.Join("\n", wrappedParts);

        const int TitleH = 52;
        const int HintH = 34;
        const int PadY = 22;
        int maxBoxH = Math.Max(160, Math.Max(height - 24, Game1.uiViewport.Height - 48));
        int maxBodyH = Math.Max(40, maxBoxH - TitleH - HintH - PadY * 2);
        float bodyH = Game1.smallFont.MeasureString(body).Y;
        float scale = 1f;
        if (bodyH > maxBodyH)
        {
            // Narrow phones may use the 0.90 safety floor; PC / Deck keep 1.0 and trim the last lines cleanly
            scale = Math.Max(CrispFloor, maxBodyH / bodyH);
            if (bodyH * scale > maxBodyH)
            {
                string[] lines = body.Split('\n');
                int keep = Math.Max(1, (int)Math.Floor(maxBodyH / Math.Max(1f, Game1.smallFont.LineSpacing * scale)));
                if (lines.Length > keep)
                {
                    lines[keep - 1] = lines[keep - 1].TrimEnd() + "...";
                    body = string.Join("\n", lines.Take(keep));
                }
            }
            bodyH = Game1.smallFont.MeasureString(body).Y * scale;
        }

        _guideBody = body;
        _guideBodyScale = scale;
        int boxH = Math.Min(maxBoxH, (int)Math.Ceiling(bodyH) + TitleH + HintH + PadY * 2);
        // Centered on the menu, but allowed to grow past it (kept fully inside the viewport with a 16 px margin)
        int boxY = yPositionOnScreen + (height - boxH) / 2;
        boxY = Math.Clamp(boxY, 16, Math.Max(16, Game1.uiViewport.Height - 16 - boxH));
        _guideBoxRect = new Rectangle(
            xPositionOnScreen + (width - boxW) / 2,
            boxY,
            boxW,
            boxH);
    }

    private void RebuildEmpireTabLayout(bool compact)
    {
        _empireCards.Clear();
        _empireHeaderRect = Rectangle.Empty;
        for (int k = 0; k < 4; k++) _empireKpiRects[k] = Rectangle.Empty;
        _empireScrollUpBtn = Rectangle.Empty;
        _empireScrollDownBtn = Rectangle.Empty;
        _empireTotalBranches = 0;
        _empireCombinedSavings = 0;
        _empireCombinedEarned = 0;
        _empireTotalBuildings = 0;

        if (!_hasAnyIndependentBranch || _activeTab != FamilyHubTab.Empire)
            return;

        // Pre-cache localized tooltips once per layout rebuild (0 per-frame GC)
        _empireKpiLabels[0] = I18n.Get("grown_child.empire.kpi_branches");
        _empireKpiLabels[1] = I18n.Get("grown_child.empire.kpi_savings");
        _empireKpiLabels[2] = I18n.Get("grown_child.empire.kpi_earned");
        _empireKpiLabels[3] = I18n.Get("grown_child.empire.kpi_buildings");
        _empireKpiTips[0] = I18n.Get("grown_child.qol.tip.kpi_branches");
        _empireKpiTips[1] = I18n.Get("grown_child.qol.tip.kpi_savings");
        _empireKpiTips[2] = I18n.Get("grown_child.qol.tip.kpi_earned");
        _empireKpiTips[3] = I18n.Get("grown_child.qol.tip.kpi_buildings");
        _tipEngineLive = I18n.Get("grown_child.qol.tip.engine_live");
        _tipEngineOffscreen = I18n.Get("grown_child.qol.tip.engine_offscreen");
        _tipBtnView = I18n.Get("grown_child.qol.tip.btn_view");
        _tipBtnTasks = I18n.Get("grown_child.qol.tip.btn_tasks");
        _tipBtnDonate = I18n.Get("grown_child.qol.tip.btn_donate");
        _lblEmpView = I18n.Get("grown_child.qol.btn.view_estate");
        _lblEmpTasks = I18n.Get("grown_child.qol.btn.tasks");
        _lblEmpDonate = I18n.Get("grown_child.qol.btn.donate");
        _lblEmpTerritory = I18n.Get("grown_child.territory.btn_define");
        _lblEmpClearZones = I18n.Get("grown_child.territory.btn_clear_zones");
        _lblEmpClearFullMap = I18n.Get("grown_child.territory.btn_clear_full_map");
        _tipEmpClearZones = I18n.Get("grown_child.territory.tip_clear_zones");
        _tipEmpClearFullMap = I18n.Get("grown_child.territory.tip_clear_full_map");
        _lblEmpMove = I18n.Get("grown_child.estate.btn_move_building");
        _lblEmpExpand = I18n.Get("grown_child.empire.btn_activate_expansion");
        _lblEmpManageRanch = I18n.Get("grown_child.ranch.non_buildable.btn_manage");
        _lblEmpNameBranch = I18n.Get("grown_child.branch_sign.btn_name");
        _tipBtnManageRanch = I18n.Get("grown_child.ranch.non_buildable.tip_manage");
        _tipBtnNameBranch = I18n.Get("grown_child.branch_sign.tip_name");
        _empirePageCounter = string.Empty;

        int headerH = compact ? 74 : 82;
        _empireHeaderRect = new Rectangle(_bodyRect.X, _bodyRect.Y, _bodyRect.Width, headerH);

        int padX = 14;
        int kpiGap = 10;
        int kpiW = (_empireHeaderRect.Width - padX * 2 - kpiGap * 3) / 4;
        int kpiY = _empireHeaderRect.Y + 8;
        int kpiH = _empireHeaderRect.Height - 16;
        for (int k = 0; k < 4; k++)
            _empireKpiRects[k] = new Rectangle(_empireHeaderRect.X + padX + (kpiW + kpiGap) * k, kpiY, kpiW, kpiH);

        var allBranches = new List<(int SnapIdx, FamilyChildSnapshot Snap, GrownChildProfile Prof)>();
        // QA Fix B (Q18): rows of quick-action buttons actually needed (width-driven, up to 8 buttons), worst case
        // inner width = card with the scroll column; the card height reserves exactly that many rows.
        int maxButtonRows = 1;
        int approxCardInnerW = Math.Max(260, _bodyRect.Width - 52 - 32);
        bool anyResourceBars = false;
        for (int i = 0; i < _snapshots.Count; i++)
        {
            var s = _snapshots[i];
            if (s.IsGrown && s.Profile != null && s.Profile.IsIndependent)
            {
                allBranches.Add((i, s, s.Profile));
                if (HasResourceBars(s.NextBuildForecast))
                    anyResourceBars = true;
                var bp = s.Profile;
                var bTerr = bp.Territory ?? new ChildTerritoryData();
                bool bOwner = bp.OwnerFarmerId == _owner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer);
                int bBtnCount = 1; // view
                if (bOwner && bp.IsExpansionActive) bBtnCount += 2; // tasks + donate
                if (bOwner)
                {
                    bBtnCount += 3; // territory + clear_mode + name_branch
                    if (GrownChildRanchService.CanManageNonBuildableRanch(bp, out _, out _, out _)) bBtnCount++;
                    if (GrownChildEstateBuilderService.HasAnyMovableOwnedBuilding(bp)) bBtnCount++;
                    int bDaysInd = bp.IndependentOnTotalDay > 0 ? Math.Max(0, Game1.Date.TotalDays - bp.IndependentOnTotalDay) : 0;
                    bool bMeetsExp = !bTerr.ExpansionUnlocked
                        && bDaysInd >= GrownChildExpansionService.RequiredDaysIndependentForExpansion
                        && (bTerr.UsesExistingHouse || bp.BigCottageUpgraded)
                        && !GrownChildRegistryService.Instance.HasBlockingMilestonePending(bp);
                    if (bMeetsExp && (bTerr.ExpansionPrompted || GrownChildExpansionService.IsEligibleForExpansionProposal(bp)))
                        bBtnCount++;
                }
                int bPerRow = EmpireButtonsPerRow(bBtnCount, approxCardInnerW, EmpireButtonGapX);
                maxButtonRows = Math.Max(maxButtonRows, (bBtnCount + bPerRow - 1) / bPerRow);
            }
        }

        RebuildEmpireCards(compact, allBranches, maxButtonRows, anyResourceBars);
    }

    /// <summary>Second half of <see cref="RebuildEmpireTabLayout"/>: lay out one card per family branch.</summary>
    private void RebuildEmpireCards(bool compact, List<(int SnapIdx, FamilyChildSnapshot Snap, GrownChildProfile Prof)> allBranches, int maxButtonRows, bool anyResourceBars)
    {
        int cardsTop = _empireHeaderRect.Bottom + 10;
        int cardsAvailH = Math.Max(235, _bodyRect.Bottom - cardsTop);
        int cardGap = 10;
        // v9.0.0 Crisp typography: a branch card holds 5-7 text rows at 1.0 + the resource bars + 1-2 button rows.
        // 2 cards are shown only when both are roomy at 1.0; otherwise 1 wide, comfortable card per view
        // (arrows / mouse wheel / shoulder buttons switch branches).
        int emLineH = Game1.smallFont.LineSpacing;
        int emBtnH = compact ? (maxButtonRows >= 2 ? 36 : 42) : 46;
        int baseMinCardH = 24 + 7 * (emLineH + 4) + maxButtonRows * emBtnH + (maxButtonRows - 1) * 6 + 18;
        int minCardH = baseMinCardH + (anyResourceBars ? EmpireBarBlockH : 0);
        int cardH;
        if (cardsAvailH >= minCardH * 2 + cardGap)
        {
            _visibleEmpireCards = 2;
            cardH = Math.Min(minCardH + 40, (cardsAvailH - cardGap) / 2);
        }
        else
        {
            _visibleEmpireCards = 1;
            cardH = Math.Max(Math.Min(cardsAvailH, minCardH + 120), Math.Min(minCardH, Math.Max(235, cardsAvailH)));
        }

        _empireTotalBranches = allBranches.Count;
        int maxScroll = Math.Max(0, allBranches.Count - _visibleEmpireCards);
        _empireScrollOffset = Math.Clamp(_empireScrollOffset, 0, maxScroll);

        int listW = maxScroll > 0 ? _bodyRect.Width - 52 : _bodyRect.Width;
        if (maxScroll > 0)
        {
            int arrowColX = _bodyRect.Right - 42;
            _empireScrollUpBtn = new Rectangle(arrowColX, cardsTop + 6, 38, 38);
            _empireScrollDownBtn = new Rectangle(arrowColX, cardsTop + Math.Max(90, cardH * _visibleEmpireCards + cardGap * (_visibleEmpireCards - 1) - 44), 38, 38);
            _empirePageCounter = $"{_empireScrollOffset + 1}/{allBranches.Count}";
        }

        for (int i = 0; i < allBranches.Count; i++)
        {
            var snap = allBranches[i].Snap;
            var p = allBranches[i].Prof;
            var terr = p.Territory ?? new ChildTerritoryData();
            var ownedBldgs = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(p, out _);
            _empireCombinedSavings += p.SavingsGold;
            _empireCombinedEarned += p.TotalGoldEarned;
            _empireTotalBuildings += ownedBldgs.Count;

            if (i < _empireScrollOffset || i >= _empireScrollOffset + _visibleEmpireCards)
                continue;

            int row = i - _empireScrollOffset;
            Rectangle cardRect = new(_bodyRect.X, cardsTop + row * (cardH + cardGap), listW, cardH);

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
            string locLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, p.EffectiveTerritoryLocationName);
            bool isRealtime = GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(p, terrLoc);
            bool isOwnerOrSingle = p.OwnerFarmerId == _owner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer);
            bool canManageRanch = isOwnerOrSingle && GrownChildRanchService.CanManageNonBuildableRanch(p, out _, out _, out _);
            bool canMove = isOwnerOrSingle && GrownChildEstateBuilderService.HasAnyMovableOwnedBuilding(p);
            int daysSinceInd = p.IndependentOnTotalDay > 0 ? Math.Max(0, Game1.Date.TotalDays - p.IndependentOnTotalDay) : 0;
            bool meetsExpansionPrereqs = !terr.ExpansionUnlocked
                && daysSinceInd >= GrownChildExpansionService.RequiredDaysIndependentForExpansion
                && (terr.UsesExistingHouse || p.BigCottageUpgraded)
                && !GrownChildRegistryService.Instance.HasBlockingMilestonePending(p);
            bool canExpand = isOwnerOrSingle
                && meetsExpansionPrereqs
                && (terr.ExpansionPrompted || GrownChildExpansionService.IsEligibleForExpansionProposal(p));
            bool canTasksAndDonate = isOwnerOrSingle && p.IsExpansionActive;

            string FormatOwnedBuildingForBranch(StardewValley.Buildings.Building bld)
            {
                string bName = GrownChildEstateBuilderService.GetLocalizedBuildingName(bld);
                var bLoc = GrownChildEstateBuilderService.FindLocationContainingBuilding(bld, p);
                if (bLoc != null && terrLoc != null
                    && !ReferenceEquals(bLoc, terrLoc)
                    && !string.Equals(bLoc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                {
                    string remoteMap = GrownChildFamilyStatusService.LocalizeLocationName(bLoc.NameOrUniqueName, p);
                    return $"{bName} ({remoteMap})";
                }
                return bName;
            }

            string bldgSummary = ownedBldgs.Count > 0
                ? string.Join(", ", ownedBldgs.Select(FormatOwnedBuildingForBranch).Take(4))
                : I18n.Get("grown_child.empire.none_buildings");

            int daysLeft = Math.Max(0, GrownChildExpansionService.RequiredDaysIndependentForExpansion - daysSinceInd);
            string expStatus = terr.ExpansionUnlocked
                ? I18n.Get("grown_child.empire.status_active")
                : (daysLeft == 0
                    ? I18n.Get("grown_child.empire.status_ready")
                    : I18n.Get("grown_child.empire.status_days", new { days = daysLeft.ToString() }));
            string boundsStr = terr.HasBounds
                ? $"{terr.BoundsWidth}x{terr.BoundsHeight}"
                : I18n.Get("grown_child.empire.full_map");

            string metaLine = I18n.Get("grown_child.empire.branch_meta", new
            {
                level = terr.ExpansionLevel.ToString(),
                status = expStatus,
                bounds = boundsStr,
                savings = p.SavingsGold.ToString("N0")
            });
            string resourcesLine = !string.IsNullOrWhiteSpace(snap.BackpackEmpireLine)
                ? $"{snap.BackpackEmpireLine} | {bldgSummary}"
                : I18n.Get("grown_child.empire.branch_resources", new
                {
                    wood = terr.WoodCount.ToString(),
                    stone = terr.StoneCount.ToString(),
                    fiber = terr.FiberCount.ToString(),
                    buildings = bldgSummary
                });

            string forecastLine = GrownChildEstateBuilderService.FormatForecastSummaryLine(snap.NextBuildForecast);
            bool forecastWarn = string.Equals(snap.NextBuildForecast?.StatusKind, "no_space", StringComparison.OrdinalIgnoreCase);

            string prodLine = I18n.Get("grown_child.qol.live.prod_line", new
            {
                planted = snap.CropsPlanted.ToString(),
                ready = snap.CropsReady.ToString(),
                working = snap.MachinesWorking.ToString(),
                mReady = snap.MachinesReady.ToString(),
                forestry = snap.ForestryTodayCount.ToString(),
                cap = GrownChildTerritoryWorkDirector.MaxDailyForestryGathers.ToString()
            });
            if (!string.IsNullOrWhiteSpace(snap.FishPondSpeciesLabel))
            {
                string pondPart = I18n.Get("grown_child.qol.live.pond_line", new
                {
                    species = snap.FishPondSpeciesLabel,
                    occ = snap.FishPondOccupants.ToString(),
                    max = snap.FishPondMaxOccupants.ToString()
                });
                if (snap.FishPondHasOutput)
                    pondPart += " " + I18n.Get("grown_child.qol.live.pond_ready_tag");
                prodLine += " | " + pondPart;
            }

            string modeLabel = isRealtime
                ? I18n.Get("grown_child.empire.mode_live")
                : I18n.Get("grown_child.empire.mode_offscreen");
            int badgeW = Math.Clamp((int)Math.Ceiling(Game1.smallFont.MeasureString(modeLabel).X) + 24, 120, 230);
            Rectangle badgeRect = new(cardRect.Right - 16 - badgeW, cardRect.Y + 10, badgeW, 30);

            // Lay out quick action buttons cleanly in 1 row (<=3 buttons) or 2 tidy rows (4-9 buttons)
            var activeKeys = new List<string>(9) { "view" };
            if (canTasksAndDonate)
            {
                activeKeys.Add("tasks");
                activeKeys.Add("donate");
            }
            if (isOwnerOrSingle)
            {
                activeKeys.Add("name_branch");
                if (canManageRanch) activeKeys.Add("manage_ranch");
                activeKeys.Add("territory");
                activeKeys.Add("clear_mode");
                if (canMove) activeKeys.Add("move");
                if (canExpand) activeKeys.Add("expand");
            }

            int innerPadX = 16;
            int innerW = Math.Max(260, cardRect.Width - innerPadX * 2);
            int btnH = emBtnH;
            int btnGapX = EmpireButtonGapX;
            int btnGapY = 6;
            // QA Fix B (Q18): balanced rows (1-2 normally, up to 4 on very narrow cards) so every button keeps >= EmpireMinButtonW at 1.0 (720p, 1080p,
            // 140 % UI scale, Android ~800px), instead of a fixed 2-row split that crushed 8 buttons to ~60-170px.
            int perRow = EmpireButtonsPerRow(activeKeys.Count, innerW, btnGapX);
            int buttonRows = (activeKeys.Count + perRow - 1) / perRow;
            int buttonsBlockH = buttonRows * btnH + (buttonRows - 1) * btnGapY;
            int buttonsTopY = cardRect.Bottom - buttonsBlockH - 10;

            // Compute comfortable vertical text layout strictly above the buttons block (rowProductionY + 26 <= buttonsTopY - 8 guaranteed!)
            int textTopY = cardRect.Y + 12;
            // v9.0 Reserve one row for the next-build resource micro-bars (drawn right under the forecast)
            bool showBars = HasResourceBars(snap.NextBuildForecast);
            int barBlockH = showBars ? EmpireBarBlockH : 0;
            int maxTextBottom = buttonsTopY - 8 - barBlockH;
            int textAvailH = Math.Max(110, maxTextBottom - textTopY);
            int lineH = Math.Max(26, Game1.smallFont.LineSpacing);
            bool allow2LineForecast = textAvailH >= lineH * 6 + 16;
            bool allow2LineProd = textAvailH >= lineH * 7 + 16;

            string wrappedForecast = WrapEmpireTextMaxLines(forecastLine, innerW, allow2LineForecast ? 2 : 1, out int forecastLines);
            if (!allow2LineProd && forecastLines == 1 && textAvailH >= lineH * 6 + 16)
                allow2LineProd = true;
            string wrappedProd = WrapEmpireTextMaxLines(prodLine, innerW, allow2LineProd ? 2 : 1, out int prodLines);

            int totalTextLines = 3 + forecastLines + prodLines; // Title + Meta + Resources + Forecast + Production
            int rowGap = Math.Clamp((textAvailH - totalTextLines * lineH) / 4, 2, 8);
            int singleStep = Math.Clamp(lineH + rowGap, 26, 35);
            int titleStep = Math.Max(singleStep, 32);
            int prodBlockH = Math.Max(26, prodLines * lineH);
            int neededH = titleStep + singleStep * 2 + forecastLines * lineH + rowGap + prodBlockH;
            if (neededH > textAvailH)
            {
                // Tighten row spacing cleanly so production text NEVER overlaps buttons on any resolution/UI scale
                int fixedProdAndTitle = prodBlockH + 28;
                int remForMiddle = Math.Max(60, textAvailH - fixedProdAndTitle);
                // v9.0.0 Rows stay at 1.0, so the step never drops below one text line
                singleStep = Math.Max(lineH, remForMiddle / (2 + forecastLines));
                titleStep = Math.Max(lineH + 2, Math.Min(32, textAvailH - prodBlockH - singleStep * (2 + forecastLines)));
                rowGap = 2;
            }

            int rowTitleY = textTopY;
            int rowMetaY = rowTitleY + titleStep;
            int rowResourcesY = rowMetaY + singleStep;
            int rowForecastY = rowResourcesY + singleStep;
            int rowProductionY = Math.Min(maxTextBottom - prodBlockH, rowForecastY + forecastLines * Math.Min(lineH, singleStep) + rowGap);
            int rowBarsY = rowProductionY;
            rowProductionY += barBlockH;

            string branchName = GrownChildBranchSignService.ResolveEffectiveBranchName(p);
            string specialtyLabel = GrownChildBranchSignService.ResolveSpecialtyLabel(p);
            string cardTitle = branchName.Contains(p.DisplayName, StringComparison.OrdinalIgnoreCase)
                ? $"{branchName} ({specialtyLabel}) - {locLabel}"
                : $"{branchName} - {p.DisplayName} ({specialtyLabel}) - {locLabel}";

            var card = new EmpireBranchCardLayout
            {
                SnapshotIndex = allBranches[i].SnapIdx,
                Profile = p,
                TitleLine = cardTitle,
                MetaLine = metaLine,
                ResourcesLine = resourcesLine,
                WrappedForecast = wrappedForecast,
                ForecastIsWarning = forecastWarn,
                WrappedProduction = wrappedProd,
                ModeBadgeLabel = modeLabel,
                IsRealtimeMode = isRealtime,
                CanMoveBuilding = canMove,
                ClearEntireReachableMap = terr.ClearEntireReachableMap,
                TipMove = canMove ? GrownChildEstateBuilderService.ResolveMoveBuildingTooltip(p) : string.Empty,
                CanPromptExpansion = canExpand,
                IsOwnerOrSingle = isOwnerOrSingle,
                CardRect = cardRect,
                BadgeRect = badgeRect,
                RowTitleY = rowTitleY,
                RowMetaY = rowMetaY,
                RowResourcesY = rowResourcesY,
                RowForecastY = rowForecastY,
                RowProductionY = rowProductionY
            };
            if (showBars && snap.NextBuildForecast is { } barsForecast)
                LayoutResourceBars(card, barsForecast, cardRect.X + innerPadX, rowBarsY, innerW);

            {
                // Same width for every button (single row capped at 260px); a shorter last row is centered
                int bw = (innerW - (perRow - 1) * btnGapX) / perRow;
                if (buttonRows == 1)
                    bw = Math.Min(260, bw);
                for (int bIdx = 0; bIdx < activeKeys.Count; bIdx++)
                {
                    int rowIdx = bIdx / perRow;
                    int colIdx = bIdx % perRow;
                    int inThisRow = Math.Min(perRow, activeKeys.Count - rowIdx * perRow);
                    int rowW = inThisRow * bw + (inThisRow - 1) * btnGapX;
                    int startX = cardRect.X + innerPadX + (innerW - rowW) / 2;
                    int by = buttonsTopY + rowIdx * (btnH + btnGapY);
                    AssignEmpireButtonRect(card, activeKeys[bIdx], new Rectangle(startX + colIdx * (bw + btnGapX), by, bw, btnH));
                }
            }

            _empireCards.Add(card);
        }

        _empireKpiValues[0] = _empireTotalBranches.ToString();
        _empireKpiValues[1] = $"{_empireCombinedSavings:N0}g";
        _empireKpiValues[2] = $"{_empireCombinedEarned:N0}g";
        _empireKpiValues[3] = _empireTotalBuildings.ToString();
    }

    /// <summary>v9.0.0 Cached label of an Overview quick-action key (layout-time width checks only).</summary>
    private string GetOverviewActionLabel(string key) => key switch
    {
        "milestone" => _milestoneBtnLabel,
        "lend" => _lblLend,
        "zone" => _lblZone,
        "territory" => _lblTerritory,
        "move_building" => _lblMoveBuilding,
        "old_cottage" => _lblOldCottage,
        "travel" => _lblTravel,
        "career" => _lblSwitchCareer,
        "edit" => _lblEditAppearance,
        "vanilla_growth" => _lblVanillaGrowth,
        _ => string.Empty
    };

    private void AssignOverviewActionButtonRect(string key, Rectangle rect)
    {
        switch (key)
        {
            case "milestone": _btnMilestone = rect; break;
            case "lend": _btnLend = rect; break;
            case "zone": _btnZoneOrRanch = rect; break;
            case "territory": _btnTerritory = rect; break;
            case "move_building": _btnMoveBuilding = rect; break;
            case "old_cottage": _btnOldCottage = rect; break;
            case "travel": _btnTravel = rect; break;
            case "career": _btnSwitchCareer = rect; break;
            case "edit": _btnEditAppearance = rect; break;
            case "vanilla_growth":
                // Single centered button sized to its label at 1.0 (never wider than the bar)
                int wantW = Math.Clamp((int)Math.Ceiling(Game1.smallFont.MeasureString(_lblVanillaGrowth).X) + 48, 220, Math.Max(220, rect.Width));
                wantW = Math.Min(wantW, rect.Width);
                _btnVanillaGrowth = new Rectangle(rect.X + (rect.Width - wantW) / 2, rect.Y, wantW, rect.Height);
                break;
        }
    }

    private const int EmpireButtonGapX = 8;
    private const int EmpireMinButtonW = 150;

    /// <summary>
    /// QA Fix B (Q18): buttons per row for a branch card. One row while every button keeps EmpireMinButtonW; otherwise
    /// as many columns as fit (2-4), balanced across rows (8 -> 4+4 / 3+3+2, 5 -> 3+2).
    /// </summary>
    private static int EmpireButtonsPerRow(int count, int innerW, int gapX)
    {
        count = Math.Max(1, count);
        if (count <= 3 && (innerW - (count - 1) * gapX) / count >= EmpireMinButtonW)
            return count;
        int fit = Math.Clamp((innerW + gapX) / (EmpireMinButtonW + gapX), 2, 4);
        int rows = (count + fit - 1) / fit;
        return Math.Max(1, (count + rows - 1) / rows);
    }

    private static void AssignEmpireButtonRect(EmpireBranchCardLayout card, string key, Rectangle rect)
    {
        switch (key)
        {
            case "view": card.BtnView = rect; break;
            case "tasks": card.BtnTasks = rect; break;
            case "donate": card.BtnDonate = rect; break;
            case "territory": card.BtnTerritory = rect; break;
            case "clear_mode": card.BtnClearMode = rect; break;
            case "move": card.BtnMove = rect; break;
            case "expand": card.BtnExpand = rect; break;
            case "manage_ranch": card.BtnManageRanch = rect; break;
            case "name_branch": card.BtnNameBranch = rect; break;
        }
    }

    /// <summary>v9.0 True when the next planned build lists at least one required resource (Gold / Wood / Stone).</summary>
    private static bool HasResourceBars(EstateNextBuildForecast? fc)
    {
        if (fc == null)
            return false;
        if (string.Equals(fc.StatusKind, "locked", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fc.StatusKind, "all_done", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fc.StatusKind, "non_buildable", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fc.StatusKind, "paused_by_player", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fc.StatusKind, "under_construction", StringComparison.OrdinalIgnoreCase))
            return false;
        return fc.RequiredGold > 0 || fc.RequiredWood > 0 || fc.RequiredStone > 0;
    }

    /// <summary>
    /// v9.0 Lays out up to 3 side-by-side micro-bars (only the resources with a requirement), with the exact
    /// "current / required" text and a soft green fill once a resource reaches 100 %. Layout-time only.
    /// </summary>
    private static void LayoutResourceBars(EmpireBranchCardLayout card, EstateNextBuildForecast fc, int x, int y, int availW)
    {
        card.BarCount = 0;
        void AddBar(string i18nKey, int have, int need)
        {
            if (need <= 0 || card.BarCount >= 3)
                return;
            int idx = card.BarCount++;
            card.BarLabels[idx] = I18n.Get(i18nKey, new
            {
                have = Math.Max(0, have).ToString("N0"),
                need = need.ToString("N0")
            });
            card.BarDone[idx] = have >= need;
            card.BarTextScale[idx] = Math.Clamp((float)Math.Max(0, have) / need, 0f, 1f); // temporarily the fill %
        }

        AddBar("grown_child.qol.forecast.gold_part", fc.CurrentGold, fc.RequiredGold);
        AddBar("grown_child.qol.forecast.wood_part", fc.CurrentWood, fc.RequiredWood);
        AddBar("grown_child.qol.forecast.stone_part", fc.CurrentStone, fc.RequiredStone);
        if (card.BarCount == 0)
            return;

        const int Gap = 16;
        int barW = Math.Max(40, (availW - Gap * (card.BarCount - 1)) / card.BarCount);
        int labelH = Game1.smallFont.LineSpacing;
        for (int i = 0; i < card.BarCount; i++)
        {
            float pct = card.BarTextScale[i];
            int colX = x + i * (barW + Gap);
            // Label on top at a sharp 1.0 (truncated once here if a very narrow column cannot hold it)
            card.BarLabels[i] = TruncateToWidth(card.BarLabels[i], Game1.smallFont, barW - 2f);
            card.BarTextScale[i] = 1.0f;
            card.BarTextPos[i] = new Vector2(colX, y);

            // Clean 12 px bar underneath: gold fill while in progress, green at 100 %
            Rectangle bar = new(colX + 1, y + labelH + 2, barW - 2, EmpireBarH);
            card.BarRects[i] = bar;
            int fillW = card.BarDone[i] ? bar.Width : (int)Math.Round(bar.Width * pct);
            card.BarFillRects[i] = fillW > 0 ? new Rectangle(bar.X, bar.Y, fillW, bar.Height) : Rectangle.Empty;
        }
    }

    private static string WrapEmpireTextMaxLines(string text, int maxWidthPx, int maxLines, out int lineCount)
    {
        lineCount = 1;
        if (string.IsNullOrWhiteSpace(text) || maxWidthPx <= 24)
            return string.Empty;

        if (maxLines <= 1)
            return TruncateToWidth(text, Game1.smallFont, maxWidthPx);

        string wrapped = Game1.parseText(text, Game1.smallFont, maxWidthPx);
        string[] lines = wrapped.Replace("\r", string.Empty).Split('\n');
        if (lines.Length <= maxLines)
        {
            lineCount = Math.Max(1, lines.Length);
            return wrapped;
        }

        var kept = new string[maxLines];
        for (int i = 0; i < maxLines - 1; i++)
            kept[i] = lines[i];

        string remainder = string.Join(" ", lines.Skip(maxLines - 1));
        kept[maxLines - 1] = TruncateToWidth(remainder, Game1.smallFont, maxWidthPx);
        lineCount = maxLines;
        return string.Join("\n", kept);
    }

    private void BuildGamepadComponents()
    {
        string? prevSnapName = currentlySnappedComponent?.name;
        allClickableComponents = new List<ClickableComponent>();
        int cid = 7200;
        void AddComp(Rectangle r, string name)
        {
            if (r == Rectangle.Empty || r.Width <= 0 || r.Height <= 0) return;
            allClickableComponents.Add(new ClickableComponent(r, name)
            {
                myID = cid++,
                upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                rightNeighborID = ClickableComponent.SNAP_AUTOMATIC
            });
        }

        AddComp(_prevChildBtn, "prevChild");
        for (int i = 0; i < _childCardRects.Count; i++)
            AddComp(_childCardRects[i], $"childCard_{i}");
        AddComp(_nextChildBtn, "nextChild");
        AddComp(_tabOverviewBtn, "tabOverview");
        AddComp(_tabSavingsBtn, "tabSavings");
        AddComp(_tabScheduleBtn, "tabSchedule");
        AddComp(_tabEmpireBtn, "tabEmpire");
        AddComp(_btnMilestone, "btnMilestone");
        AddComp(_btnLend, "btnLend");
        AddComp(_btnZoneOrRanch, "btnZone");
        AddComp(_btnTerritory, "btnTerritory");
        AddComp(_btnMoveBuilding, "btnMoveBuilding");
        AddComp(_btnOldCottage, "btnOldCottage");
        AddComp(_btnTravel, "btnTravel");
        AddComp(_btnSwitchCareer, "btnSwitchCareer");
        AddComp(_btnEditAppearance, "btnEdit");
        AddComp(_btnVanillaGrowth, "btnVanillaGrowth");
        // v9.0.1 Toddler view: no snap targets for the hidden grown-child tab contents
        bool grownSelected = Selected?.IsGrown == true;
        if (grownSelected && _activeTab == FamilyHubTab.Savings)
        {
            AddComp(_scrollUpBtn, "scrollUp");
            AddComp(_scrollDownBtn, "scrollDown");
        }
        else if (grownSelected && _activeTab == FamilyHubTab.Schedule)
        {
            for (int i = 0; i < _scheduleRowRects.Count; i++)
                AddComp(_scheduleRowRects[i], $"schedRow_{i}");
        }
        else if (grownSelected && _activeTab == FamilyHubTab.Empire)
        {
            AddComp(_empireScrollUpBtn, "empireScrollUp");
            AddComp(_empireScrollDownBtn, "empireScrollDown");
            for (int i = 0; i < _empireCards.Count; i++)
            {
                AddComp(_empireCards[i].BtnView, $"empView_{i}");
                AddComp(_empireCards[i].BtnTasks, $"empTasks_{i}");
                AddComp(_empireCards[i].BtnDonate, $"empDonate_{i}");
                AddComp(_empireCards[i].BtnTerritory, $"empTerr_{i}");
                AddComp(_empireCards[i].BtnClearMode, $"empClearMode_{i}");
                AddComp(_empireCards[i].BtnMove, $"empMove_{i}");
                AddComp(_empireCards[i].BtnExpand, $"empExp_{i}");
                AddComp(_empireCards[i].BtnManageRanch, $"empManageRanch_{i}");
                AddComp(_empireCards[i].BtnNameBranch, $"empNameBranch_{i}");
            }
        }
        AddComp(_btnGuide, "btnGuide");
        if (upperRightCloseButton != null)
            allClickableComponents.Add(upperRightCloseButton);

        if (Game1.options.SnappyMenus && allClickableComponents.Count > 0)
        {
            var matched = !string.IsNullOrEmpty(prevSnapName)
                ? allClickableComponents.FirstOrDefault(c => string.Equals(c.name, prevSnapName, StringComparison.Ordinal))
                : null;
            currentlySnappedComponent = matched ?? allClickableComponents[0];
            snapCursorToCurrentSnappedComponent();
        }
    }

    public override void snapToDefaultClickableComponent()
    {
        if (allClickableComponents != null && allClickableComponents.Count > 0)
        {
            currentlySnappedComponent = allClickableComponents[0];
            snapCursorToCurrentSnappedComponent();
        }
    }

    private void DisposeAllPortraits()
    {
        foreach (var tex in _portraitCache.Values)
        {
            try { tex?.Dispose(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Hub] Non-critical UI step skipped: {vbEx.Message}", LogLevel.Trace); }
        }
        _portraitCache.Clear();
    }

    protected override void cleanupBeforeExit()
    {
        DisposeAllPortraits();
        base.cleanupBeforeExit();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void emergencyShutDown()
    {
        DisposeAllPortraits();
        base.emergencyShutDown();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        RecalculateLayout();
    }

    /// <summary>
    /// v9.0.1 Growth safety net for a vanilla toddler card. "grow_now" closes the Hub and queues the growth cutscene in the
    /// launcher's protected slot; "reactivate" undoes any deferral and refreshes the card in place.
    /// </summary>
    private void HandleVanillaGrowthButton(FamilyChildSnapshot snap)
    {
        if (_actionDispatched || snap.VanillaChild == null)
            return;

        string childName = snap.VanillaChild.Name;
        if (_vanillaGrowthMode == "reactivate")
        {
            GrownChildRegistryService.Instance.ReactivateChildGrowth(_owner.UniqueMultiplayerID, childName);
            GrownChildFamilyStatusService.Instance.InvalidateChildCache();
            Game1.playSound("coin");
            Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.growth.hud_reactivated", new { childName = snap.DisplayName }), HUDMessage.newQuest_type));
            ReloadSnapshots(snap.Key);
            RecalculateLayout();
            return;
        }

        if (_vanillaGrowthMode != "grow_now")
            return;

        var ownerRef = _owner;
        if (!GrownChildGrowthTriggerService.Instance.TryRequestGrowthFromHub(ownerRef, childName, out string reason))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Hub] Grow-now request for '{childName}' refused: {reason}.", LogLevel.Debug);
            Game1.playSound("cancel");
            ReloadSnapshots(snap.Key);
            RecalculateLayout();
            return;
        }

        _actionDispatched = true;
        Game1.playSound("smallSelect");
        exitThisMenuNoSound();
    }

    private void SelectChildIndex(int nextIndex)
    {
        if (_snapshots.Count == 0) return;
        int wrapped = ((nextIndex % _snapshots.Count) + _snapshots.Count) % _snapshots.Count;
        if (wrapped == _selectedIndex) return;
        _selectedIndex = wrapped;
        _ledgerScrollOffset = 0;
        _selectedScheduleRowIndex = -1;
        if (_activeTab == FamilyHubTab.Empire)
            AlignEmpireScrollToSelected(snapToTop: false);
        ResolveSelectedChildActions();
        RecalculateLayout();
        Game1.playSound("shwip");
    }

    private void CloseQuickGuide()
    {
        _showQuickGuide = false;
        Game1.playSound("smallSelect");
    }

    private void SwitchTab(FamilyHubTab nextTab)
    {
        if (Selected?.IsGrown != true || _activeTab == nextTab)
            return;
        if (nextTab == FamilyHubTab.Empire && !_hasAnyIndependentBranch)
            return;
        _activeTab = nextTab;
        _ledgerScrollOffset = 0;
        _empireScrollOffset = 0;
        if (nextTab == FamilyHubTab.Empire)
            AlignEmpireScrollToSelected(snapToTop: true);
        RecalculateLayout();
        Game1.playSound("smallSelect");
    }

    /// <summary>
    /// v9.0.0 Hotfix: keeps the Business (Empire) branch list aligned with the child picked in the top strip, so the
    /// player always sees that child's card first (never branch #0 by default). RecalculateLayout clamps the offset.
    /// </summary>
    private void AlignEmpireScrollToSelected(bool snapToTop)
    {
        int branchIdx = -1;
        int count = 0;
        for (int i = 0; i < _snapshots.Count; i++)
        {
            var s = _snapshots[i];
            if (!s.IsGrown || s.Profile == null || !s.Profile.IsIndependent)
                continue;
            if (i == _selectedIndex)
                branchIdx = count;
            count++;
        }
        if (branchIdx < 0)
            return;

        int visible = Math.Max(1, _visibleEmpireCards);
        if (snapToTop || branchIdx < _empireScrollOffset)
            _empireScrollOffset = branchIdx;
        else if (branchIdx >= _empireScrollOffset + visible)
            _empireScrollOffset = branchIdx - visible + 1;
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (_showQuickGuide)
            return;
        if (_activeTab == FamilyHubTab.Empire)
        {
            int maxEmpScroll = Math.Max(0, _empireTotalBranches - _visibleEmpireCards);
            if (maxEmpScroll <= 0) return;
            int nextEmp = Math.Clamp(_empireScrollOffset + (direction > 0 ? -1 : 1), 0, maxEmpScroll);
            if (nextEmp != _empireScrollOffset)
            {
                _empireScrollOffset = nextEmp;
                RecalculateLayout();
                Game1.playSound("shiny4");
            }
            return;
        }

        if (_activeTab != FamilyHubTab.Savings || Selected?.Profile == null)
            return;
        int total = Selected.Profile.RecentLedger?.Count ?? 0;
        int maxScroll = Math.Max(0, total - _visibleLedgerRows);
        if (maxScroll <= 0) return;

        int next = Math.Clamp(_ledgerScrollOffset + (direction > 0 ? -1 : 1), 0, maxScroll);
        if (next != _ledgerScrollOffset)
        {
            _ledgerScrollOffset = next;
            Game1.playSound("shiny4");
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            if (_showQuickGuide)
            {
                CloseQuickGuide();
                return;
            }
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (_showQuickGuide)
        {
            // B / X / Y / Back close the guide first (A arrives as a left click, which also closes it); the Hub stays open
            if (b is Buttons.B or Buttons.Y or Buttons.X or Buttons.Back)
                CloseQuickGuide();
            return;
        }
        switch (b)
        {
            case Buttons.B:
                Game1.playSound("bigDeSelect");
                exitThisMenuNoSound();
                return;
            case Buttons.LeftShoulder:
                SelectChildIndex(_selectedIndex - 1);
                return;
            case Buttons.RightShoulder:
                SelectChildIndex(_selectedIndex + 1);
                return;
            case Buttons.LeftTrigger:
                if (Selected?.IsGrown == true)
                {
                    int mod = _hasAnyIndependentBranch ? 4 : 3;
                    SwitchTab((FamilyHubTab)(((int)_activeTab + mod - 1) % mod));
                }
                return;
            case Buttons.RightTrigger:
                if (Selected?.IsGrown == true)
                {
                    int mod = _hasAnyIndependentBranch ? 4 : 3;
                    SwitchTab((FamilyHubTab)(((int)_activeTab + 1) % mod));
                }
                return;
        }
        base.receiveGamePadButton(b);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        // v9.0 Quick Family Guide: any click closes the open guide; the "?" button opens it
        if (_showQuickGuide)
        {
            CloseQuickGuide();
            return;
        }
        if (_btnGuide != Rectangle.Empty && _btnGuide.Contains(x, y))
        {
            _showQuickGuide = true;
            Game1.playSound("bigSelect");
            return;
        }

        // Top child switcher
        if (_prevChildBtn != Rectangle.Empty && _prevChildBtn.Contains(x, y))
        {
            SelectChildIndex(_selectedIndex - 1);
            return;
        }
        if (_nextChildBtn != Rectangle.Empty && _nextChildBtn.Contains(x, y))
        {
            SelectChildIndex(_selectedIndex + 1);
            return;
        }
        for (int i = 0; i < _childCardRects.Count; i++)
        {
            if (_childCardRects[i] != Rectangle.Empty && _childCardRects[i].Contains(x, y))
            {
                SelectChildIndex(i);
                return;
            }
        }

        // Sub-tabs
        if (_tabOverviewBtn != Rectangle.Empty && _tabOverviewBtn.Contains(x, y)) { SwitchTab(FamilyHubTab.Overview); return; }
        if (_tabSavingsBtn != Rectangle.Empty && _tabSavingsBtn.Contains(x, y)) { SwitchTab(FamilyHubTab.Savings); return; }
        if (_tabScheduleBtn != Rectangle.Empty && _tabScheduleBtn.Contains(x, y)) { SwitchTab(FamilyHubTab.Schedule); return; }
        if (_tabEmpireBtn != Rectangle.Empty && _tabEmpireBtn.Contains(x, y)) { SwitchTab(FamilyHubTab.Empire); return; }

        // v9.0.1 Vanilla toddler card: only its own growth button is live. The grown-child tab handlers below must never
        // receive clicks while the toddler view is drawn (a remembered Empire / Schedule tab hit invisible buttons).
        var vanillaSnap = Selected;
        if (vanillaSnap != null && !vanillaSnap.IsGrown)
        {
            if (_btnVanillaGrowth != Rectangle.Empty && _btnVanillaGrowth.Contains(x, y))
                HandleVanillaGrowthButton(vanillaSnap);
            return;
        }

        if (_activeTab == FamilyHubTab.Schedule)
        {
            for (int i = 0; i < _scheduleRowRects.Count; i++)
            {
                if (!_scheduleRowRects[i].Contains(x, y))
                    continue;
                if (i != _selectedScheduleRowIndex)
                {
                    _selectedScheduleRowIndex = i;
                    RebuildScheduleDetailTexts();
                }
                Game1.playSound("smallSelect");
                return;
            }
        }

        if (_activeTab == FamilyHubTab.Empire)
        {
            if (_actionDispatched)
                return;

            int maxEmpScroll = Math.Max(0, _empireTotalBranches - _visibleEmpireCards);
            if (maxEmpScroll > 0)
            {
                if (_empireScrollUpBtn != Rectangle.Empty && _empireScrollUpBtn.Contains(x, y) && _empireScrollOffset > 0)
                {
                    _empireScrollOffset--;
                    RecalculateLayout();
                    Game1.playSound("shwip");
                    return;
                }
                if (_empireScrollDownBtn != Rectangle.Empty && _empireScrollDownBtn.Contains(x, y) && _empireScrollOffset < maxEmpScroll)
                {
                    _empireScrollOffset++;
                    RecalculateLayout();
                    Game1.playSound("shwip");
                    return;
                }
            }

            for (int i = 0; i < _empireCards.Count; i++)
            {
                var card = _empireCards[i];
                if (card.BtnView != Rectangle.Empty && card.BtnView.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireView:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null) return;
                            if (GrownChildTerritoryHelper.ResolveTerritoryLocation(liveProf) == null) return;
                            Game1.activeClickableMenu = new GrownChildFarmZoneMenu(ownerRef, liveProf, isTerritoryBoundsMode: false, isInspectOnlyMode: true);
                        });
                    return;
                }

                if (card.BtnTasks != Rectangle.Empty && card.BtnTasks.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireTasks:{cid}",
                        owner: ownerRef,
                        openAction: () => OpenTaskTogglesDialogue(cid, ownerRef));
                    return;
                }

                if (card.BtnDonate != Rectangle.Empty && card.BtnDonate.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireDonate:{cid}",
                        owner: ownerRef,
                        openAction: () => OpenDonateMaterialsDialogue(cid, ownerRef));
                    return;
                }

                if (card.BtnTerritory != Rectangle.Empty && card.BtnTerritory.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireTerritory:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null) return;
                            // v8.4.0: map selector first when 2+ expansion maps are unlocked (Act 3)
                            GrownChildExpansionMapSelectorMenu.OpenTerritoryZoneFlow(ownerRef, liveProf);
                        });
                    return;
                }

                if (card.BtnClearMode != Rectangle.Empty && card.BtnClearMode.Contains(x, y))
                {
                    bool nextFullMap = !(card.Profile.Territory?.ClearEntireReachableMap == true);
                    if (GrownChildEstateBuilderService.Instance.ApplySetClearEntireMap(
                        card.Profile,
                        nextFullMap,
                        showLocalFeedback: true,
                        actingFarmerId: _owner.UniqueMultiplayerID))
                    {
                        int savedScroll = _empireScrollOffset;
                        ReloadSnapshots(Selected?.Key);
                        _empireScrollOffset = savedScroll;
                        RecalculateLayout();
                    }
                    else
                    {
                        Game1.playSound("cancel");
                    }
                    return;
                }

                if (card.BtnMove != Rectangle.Empty && card.BtnMove.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireMove:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null) return;
                            GrownChildEstateBuilderService.Instance.OpenMoveBuildingPicker(liveProf, ownerRef);
                        });
                    return;
                }

                if (card.BtnExpand != Rectangle.Empty && card.BtnExpand.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireExpand:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null) return;
                            GrownChildExpansionService.Instance.ShowExpansionProposalDialogue(liveProf, ownerRef);
                        });
                    return;
                }

                if (card.BtnManageRanch != Rectangle.Empty && card.BtnManageRanch.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireManageRanch:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null) return;
                            GrownChildRanchService.Instance.TryPromptNonBuildableRanchStrategy(liveProf, ownerRef);
                        });
                    return;
                }

                if (card.BtnNameBranch != Rectangle.Empty && card.BtnNameBranch.Contains(x, y))
                {
                    _actionDispatched = true;
                    Game1.playSound("smallSelect");
                    string cid = card.Profile.ChildNpcId;
                    var ownerRef = _owner;
                    exitThisMenuNoSound();
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"HubEmpireNameBranch:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null) return;
                            Game1.activeClickableMenu = new GrownChildBranchNameMenu(
                                ownerRef,
                                liveProf,
                                onClosedReturn: () =>
                                {
                                    Game1.activeClickableMenu = new GrownChildFamilyHubMenu(ownerRef, cid, FamilyHubTab.Empire);
                                });
                        });
                    return;
                }

                if (card.CardRect.Contains(x, y))
                {
                    SelectChildIndex(card.SnapshotIndex);
                    return;
                }
            }
            return;
        }

        ReceiveLeftClickOnSelectedChild(x, y);
    }

    /// <summary>Second half of <see cref="receiveLeftClick"/>: the buttons that act on the selected grown child.</summary>
    private void ReceiveLeftClickOnSelectedChild(int x, int y)
    {
        var snap = Selected;
        if (snap == null || !snap.IsGrown || snap.Profile == null)
            return;
        var profile = snap.Profile;

        // Savings tab scroll buttons
        if (_activeTab == FamilyHubTab.Savings)
        {
            int total = profile.RecentLedger?.Count ?? 0;
            int maxScroll = Math.Max(0, total - _visibleLedgerRows);
            if (maxScroll > 0)
            {
                if (_scrollUpBtn.Contains(x, y) && _ledgerScrollOffset > 0)
                {
                    _ledgerScrollOffset--;
                    Game1.playSound("shwip");
                    return;
                }
                if (_scrollDownBtn.Contains(x, y) && _ledgerScrollOffset < maxScroll)
                {
                    _ledgerScrollOffset++;
                    Game1.playSound("shwip");
                    return;
                }
            }
            return;
        }

        // Overview quick actions
        if (_activeTab == FamilyHubTab.Overview)
        {
            if (_actionDispatched)
                return;

            if (_btnLend != Rectangle.Empty && _btnLend.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string cid = profile.ChildNpcId;
                long uid = _owner.UniqueMultiplayerID;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubLend:{cid}",
                    owner: ownerRef,
                    openAction: () =>
                    {
                        GrownChildEconomyService.Instance.ApplyParentLoanDecision(cid, "approve_parent_loan_1000", uid, showFeedbackToLocalPlayer: true);
                    });
                return;
            }

            if (_btnZoneOrRanch != Rectangle.Empty && _btnZoneOrRanch.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string mode = _zoneBtnMode;
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubZoneOrRanch:{cid}:{mode}",
                    owner: ownerRef,
                    openAction: () =>
                    {
                        if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProfile) || liveProfile == null) return;
                        if (GrownChildTerritoryHelper.ResolveTerritoryLocation(liveProfile) == null) return;
                        if (mode == "place_coop")
                            Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(ownerRef, liveProfile, "Coop");
                        else if (mode == "place_barn")
                            Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(ownerRef, liveProfile, "Barn");
                        else
                            Game1.activeClickableMenu = new GrownChildFarmZoneMenu(ownerRef, liveProfile);
                    });
                return;
            }

            if (_btnTerritory != Rectangle.Empty && _btnTerritory.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubTerritory:{cid}",
                    owner: ownerRef,
                    openAction: () =>
                    {
                        if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProfile) || liveProfile == null) return;
                        // v8.4.0: map selector first when 2+ expansion maps are unlocked (Act 3)
                        GrownChildExpansionMapSelectorMenu.OpenTerritoryZoneFlow(ownerRef, liveProfile);
                    });
                return;
            }

            if (_btnMoveBuilding != Rectangle.Empty && _btnMoveBuilding.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubMoveBuilding:{cid}",
                    owner: ownerRef,
                    openAction: () =>
                    {
                        if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProfile) || liveProfile == null) return;
                        GrownChildEstateBuilderService.Instance.OpenMoveBuildingPicker(liveProfile, ownerRef);
                    });
                return;
            }

            if (_btnTravel != Rectangle.Empty && _btnTravel.Contains(x, y) && _travelLocked)
            {
                Game1.playSound("cancel");
                Game1.addHUDMessage(new HudNotice(_tipTravel, HUDMessage.error_type));
                return;
            }

            if (_btnTravel != Rectangle.Empty && _btnTravel.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubTravel:{cid}",
                    owner: ownerRef,
                    openAction: () => GrownChildTravelService.Instance.OpenMenu(cid));
                return;
            }

            if (_btnOldCottage != Rectangle.Empty && _btnOldCottage.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildIndependenceService.Instance.OfferOldCottageDecision(cid, ownerRef);
                return;
            }

            if (_btnSwitchCareer != Rectangle.Empty && _btnSwitchCareer.Contains(x, y))
            {
                if ((profile.IsIndependent && !GrownChildCareerRegistry.Resolve(profile).CanSwitchAwayFromCareer(profile))
                    || !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
                {
                    Game1.playSound("cancel");
                    if (!string.IsNullOrEmpty(_tipSwitchCareerLocked))
                        Game1.addHUDMessage(new HudNotice(_tipSwitchCareerLocked, HUDMessage.error_type));
                    return;
                }
                string nextCareer = GrownChildCareerRegistry.GetNextCareerId(profile.CareerPath);
                var nextCareerMod = GrownChildCareerRegistry.ResolveById(nextCareer);
                if (Context.IsMainPlayer)
                {
                    profile.CareerPath = nextCareer;
                    nextCareerMod.OnCareerAssigned(profile);
                    GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                    // v9.1.1 (Q08): signboard icon, territory order and trapped seeds updated immediately
                    GrownChildCareerRegistry.ApplyHostPostCareerChangeEffects(profile);
                }
                else
                {
                    var cloned = profile.Clone();
                    cloned.CareerPath = nextCareer;
                    nextCareerMod.OnCareerAssigned(cloned);
                    profile.CareerPath = nextCareer;
                    nextCareerMod.OnCareerAssigned(profile);
                    ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(cloned, isNewPromotion: false, slotIndex: cloned.SlotIndex, sourceChildName: cloned.SourceChildName);
                }
                Game1.playSound("coin");
                string careerLabel = I18n.Get(nextCareerMod.DisplayNameI18nKey);
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.family_hub.career_switched_hud", new
                {
                    childName = profile.DisplayName,
                    career = careerLabel
                }), HUDMessage.newQuest_type));
                ReloadSnapshots(profile.ChildNpcId);
                RecalculateLayout();
                return;
            }

            if (_btnEditAppearance != Rectangle.Empty && _btnEditAppearance.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubEditAppearance:{cid}",
                    owner: ownerRef,
                    openAction: () =>
                    {
                        if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProfile) || liveProfile == null) return;
                        Game1.activeClickableMenu = GrownChildCreatorMenu.CreateForEditing(
                            ownerRef,
                            liveProfile,
                            updated =>
                            {
                                if (Context.IsMainPlayer)
                                    GrownChildRegistryService.Instance.UpdatePromotedChild(updated, out _);
                                else
                                    ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(updated, isNewPromotion: false, slotIndex: updated.SlotIndex, sourceChildName: updated.SourceChildName);
                            });
                    });
                return;
            }

            if (_btnMilestone != Rectangle.Empty && _btnMilestone.Contains(x, y))
            {
                _actionDispatched = true;
                Game1.playSound("smallSelect");
                string act = _milestoneActionId;
                string cid = profile.ChildNpcId;
                var ownerRef = _owner;
                exitThisMenuNoSound();
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubMilestone:{cid}:{act}",
                    owner: ownerRef,
                    openAction: () =>
                    {
                        if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProfile) || liveProfile == null) return;
                        switch (act)
                        {
                            case "cottage":
                                GrownChildIndependenceService.Instance.ShowIndependenceRequestDialogue(liveProfile, ownerRef);
                                break;
                            case "coop":
                                GrownChildRanchService.Instance.ShowRanchBuildRequestDialogue(liveProfile, ownerRef, "Coop");
                                break;
                            case "barn":
                                GrownChildRanchService.Instance.ShowRanchBuildRequestDialogue(liveProfile, ownerRef, "Barn");
                                break;
                            case "big_cottage":
                                GrownChildEconomyService.Instance.ShowBigCottageUpgradeRequestDialogue(liveProfile, ownerRef);
                                break;
                            case "upgrade_big_coop":
                                GrownChildRanchService.Instance.ShowRanchUpgradeRequestDialogue(liveProfile, ownerRef, "BigCoop");
                                break;
                            case "upgrade_deluxe_coop":
                                GrownChildRanchService.Instance.ShowRanchUpgradeRequestDialogue(liveProfile, ownerRef, "DeluxeCoop");
                                break;
                            case "upgrade_big_barn":
                                GrownChildRanchService.Instance.ShowRanchUpgradeRequestDialogue(liveProfile, ownerRef, "BigBarn");
                                break;
                            case "upgrade_deluxe_barn":
                                GrownChildRanchService.Instance.ShowRanchUpgradeRequestDialogue(liveProfile, ownerRef, "DeluxeBarn");
                                break;
                            case "marriage":
                                GrownChildMarriageService.Instance.ShowMarriageAnnouncementDialogue(liveProfile, ownerRef);
                                break;
                        }
                    });
            }
        }
    }

    public override void draw(SpriteBatch b)
    {
        using var compactLines = CompactLines.Begin();

        int mx = Game1.getMouseX(true);
        int my = Game1.getMouseY(true);
        _cursorThisFrame = new Point(mx, my);
        _cutTextUnderCursor = null;

        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.65f);

        // Main parchment frame
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, width, height, Color.White);

        DrawTopChildStrip(b, mx, my);

        string? hoverTooltip = null;
        var snap = Selected;
        if (snap == null)
        {
            DrawEmptyFamilyView(b);
        }
        else if (!snap.IsGrown)
        {
            DrawVanillaChildView(b, snap);
        }
        else
        {
            DrawSubTabs(b, mx, my);
            switch (_activeTab)
            {
                case FamilyHubTab.Overview:
                    hoverTooltip = DrawGrownOverviewTab(b, snap, mx, my);
                    break;
                case FamilyHubTab.Savings:
                    DrawGrownSavingsTab(b, snap, mx, my);
                    break;
                case FamilyHubTab.Schedule:
                    DrawGrownScheduleTab(b, mx, my);
                    break;
                case FamilyHubTab.Empire:
                    hoverTooltip = DrawFamilyEmpireTab(b, mx, my);
                    break;
            }
        }

        upperRightCloseButton?.draw(b);

        // v9.0 "?" Quick Family Guide button (top-right, next to the close button)
        if (_btnGuide != Rectangle.Empty)
        {
            bool guideHover = !_showQuickGuide && _btnGuide.Contains(mx, my);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), _btnGuide.X, _btnGuide.Y, _btnGuide.Width, _btnGuide.Height,
                guideHover ? new Color(255, 246, 214) : new Color(244, 226, 186), 1f, drawShadow: false);
            DrawCenteredFittedText(b, GuideButtonGlyph, Game1.smallFont, _btnGuide.Center.X, _btnGuide.Y + 6, _btnGuide.Width - 8f, new Color(86, 44, 16), 0.9f);
            if (guideHover)
                hoverTooltip = _tipGuide;
        }

        // A button's own tooltip wins; otherwise a shortened text shows its full version
        hoverTooltip ??= ResolveCutTextTooltip();

        if (_showQuickGuide)
        {
            DrawQuickGuide(b);
            hoverTooltip = null;
        }

        if (!string.IsNullOrEmpty(hoverTooltip))
            drawHoverText(b, hoverTooltip, Game1.smallFont);
        drawMouse(b);
    }

    private const string GuideButtonGlyph = "?";

    private void DrawQuickGuide(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height), Color.Black * 0.45f);
        Rectangle box = _guideBoxRect;
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), box.X, box.Y, box.Width, box.Height, new Color(255, 248, 228), 1f, drawShadow: true);
        DrawCenteredFittedText(b, _guideTitle, Game1.dialogueFont, box.Center.X, box.Y + 18, box.Width - 48f, new Color(76, 38, 16), 0.70f);
        b.Draw(Game1.staminaRect, new Rectangle(box.X + 28, box.Y + 62, box.Width - 56, 2), new Color(186, 152, 108));
        GrownChildUiText.Draw(b, _guideBody, Game1.smallFont, new Vector2(box.X + 28, box.Y + 72), Game1.textColor, _guideBodyScale);
        DrawCenteredFittedText(b, _guideCloseHint, Game1.smallFont, box.Center.X, box.Bottom - 40, box.Width - 48f, new Color(120, 90, 56), 0.80f);
    }

    private static void OpenTaskTogglesDialogue(string childNpcId, Farmer owner)
    {
        if (!Context.IsWorldReady || Game1.currentLocation == null)
            return;
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var profile) || profile == null || !profile.IsExpansionActive)
            return;

        profile.Territory ??= new ChildTerritoryData();
        var unlocked = profile.Territory.UnlockedTasks;
        if (unlocked == null || unlocked.Count == 0)
            return;

        string onTag = I18n.Get("grown_child.qol.tasks.state_on");
        string offTag = I18n.Get("grown_child.qol.tasks.state_off");
        var responses = new List<Response>(unlocked.Count + 1);
        for (int i = 0; i < unlocked.Count; i++)
        {
            string tid = unlocked[i];
            bool enabled = !profile.Territory.IsTaskDisabled(tid);
            string label = $"{(enabled ? onTag : offTag)} {GrownChildEstateBuilderService.GetLocalizedTaskName(tid)}";
            // v9.0 The core / last productive task always stays ON: say so clearly in the toggle list
            if (enabled && GrownChildEstateBuilderService.IsTaskDisableLocked(profile, tid))
                label = $"{label} {I18n.Get("grown_child.qol.tasks.core_suffix")}";
            responses.Add(new Response($"toggle:{tid}", label));
        }
        responses.Add(new Response("done", Game1.content.LoadString("Strings\\UI:Cancel")));

        string question = I18n.Get("grown_child.qol.tasks.question", new { childName = profile.DisplayName });
        Execution.NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, responses.ToArray(), (_, answer) =>
        {
            if (string.IsNullOrWhiteSpace(answer) || answer == "done")
            {
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubReopenEmpireFromTasks:{childNpcId}",
                    owner: owner,
                    openAction: () =>
                    {
                        Game1.activeClickableMenu = new GrownChildFamilyHubMenu(owner, childNpcId, FamilyHubTab.Empire);
                    },
                    fromQuestionDialogue: true);
                return;
            }

            if (answer.StartsWith("toggle:", StringComparison.Ordinal))
            {
                string taskId = answer.Substring(7);
                if (GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var liveProf) && liveProf != null)
                {
                    bool nextEnabled = liveProf.Territory?.IsTaskDisabled(taskId) == true;
                    GrownChildEstateBuilderService.Instance.ApplySetTaskEnabled(liveProf, taskId, nextEnabled, showLocalFeedback: true);
                }
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubReopenTasks:{childNpcId}",
                    owner: owner,
                    openAction: () => OpenTaskTogglesDialogue(childNpcId, owner),
                    fromQuestionDialogue: true);
            }
        });
    }

    private static void OpenDonateMaterialsDialogue(string childNpcId, Farmer owner)
    {
        if (!Context.IsWorldReady || Game1.currentLocation == null)
            return;
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var profile) || profile == null || !profile.IsExpansionActive)
            return;

        int bagWood = owner.Items.CountId("(O)388");
        int bagStone = owner.Items.CountId("(O)390");
        string question = I18n.Get("grown_child.qol.donate.question", new
        {
            childName = profile.DisplayName,
            bagWood = bagWood.ToString("N0"),
            bagStone = bagStone.ToString("N0")
        });

        var responses = new[]
        {
            new Response("wood_50", I18n.Get("grown_child.qol.donate.opt_wood_50")),
            new Response("wood_100", I18n.Get("grown_child.qol.donate.opt_wood_100")),
            new Response("stone_50", I18n.Get("grown_child.qol.donate.opt_stone_50")),
            new Response("stone_100", I18n.Get("grown_child.qol.donate.opt_stone_100")),
            new Response("cancel", Game1.content.LoadString("Strings\\UI:Cancel"))
        };

        Execution.NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, responses, (who, answer) =>
        {
            if (string.IsNullOrWhiteSpace(answer) || answer == "cancel")
            {
                GrownChildMenuLauncher.Enqueue(
                    tag: $"HubReopenEmpireFromDonate:{childNpcId}",
                    owner: owner,
                    openAction: () =>
                    {
                        Game1.activeClickableMenu = new GrownChildFamilyHubMenu(owner, childNpcId, FamilyHubTab.Empire);
                    },
                    fromQuestionDialogue: true);
                return;
            }

            int wAmt = answer == "wood_50" ? 50 : (answer == "wood_100" ? 100 : 0);
            int sAmt = answer == "stone_50" ? 50 : (answer == "stone_100" ? 100 : 0);
            if ((wAmt > 0 || sAmt > 0)
                && GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var liveProf) && liveProf != null)
            {
                GrownChildEstateBuilderService.Instance.TryDonateMaterialsFromFarmer(liveProf, owner, wAmt, sAmt, showLocalFeedback: true, out _);
            }

            GrownChildMenuLauncher.Enqueue(
                tag: $"HubReopenDonate:{childNpcId}",
                owner: owner,
                openAction: () => OpenDonateMaterialsDialogue(childNpcId, owner),
                fromQuestionDialogue: true);
        });
    }

    private void DrawTopChildStrip(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _topStripRect.X, _topStripRect.Y, _topStripRect.Width, _topStripRect.Height,
            new Color(248, 234, 204), 1f, drawShadow: false);

        if (_snapshots.Count == 0)
        {
            string title = I18n.Get("grown_child.family_hub.title");
            DrawFittedText(b, title, Game1.dialogueFont, new Vector2(_topStripRect.X + 18, _topStripRect.Y + 18), _topStripRect.Width - 64f, new Color(76, 38, 16), 0.88f);
            return;
        }

        if (_prevChildBtn != Rectangle.Empty) DrawScrollArrow(b, _prevChildBtn, LeftArrowSrc, mx, my);
        if (_nextChildBtn != Rectangle.Empty) DrawScrollArrow(b, _nextChildBtn, RightArrowSrc, mx, my);

        for (int i = 0; i < _snapshots.Count && i < _childCardRects.Count; i++)
        {
            Rectangle card = _childCardRects[i];
            if (card == Rectangle.Empty) continue;

            var snap = _snapshots[i];
            bool isSel = i == _selectedIndex;
            bool isHov = card.Contains(mx, my);

            Color tint = isSel
                ? new Color(255, 240, 178)
                : (isHov ? new Color(252, 244, 224) : new Color(238, 222, 192));
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                card.X, card.Y, card.Width, card.Height, tint, 1f, drawShadow: false);

            // Mini portrait or vanilla child sprite thumbnail
            int thumbSize = Math.Min(48, card.Height - 12);
            Rectangle thumbRect = new(card.X + 10, card.Y + (card.Height - thumbSize) / 2, thumbSize, thumbSize);
            if (snap.IsGrown && _portraitCache.TryGetValue(snap.Key, out var tex) && tex != null && !tex.IsDisposed)
            {
                Rectangle src = tex.Width >= 128 ? new Rectangle(64, 0, 64, 64) : new Rectangle(0, 0, 64, 64);
                b.Draw(tex, thumbRect, src, Color.White);
            }
            else if (!snap.IsGrown && snap.VanillaChild?.Sprite?.Texture != null)
            {
                var sp = snap.VanillaChild.Sprite;
                Rectangle src = new(0, 0, Math.Max(16, sp.SpriteWidth), Math.Max(16, sp.SpriteHeight));
                b.Draw(sp.Texture, thumbRect, src, Color.White);
            }

            int tx = thumbRect.Right + 10;
            float maxW = Math.Max(60f, card.Right - tx - FrameThickness - 2f);
            // v9.0.0 Crisp typography: name + career / stage both at 1.0, truncated cleanly with "..."
            int lineH = Game1.smallFont.LineSpacing;
            bool oneLine = card.Height < lineH * 2 + FrameThickness * 2;
            int nameY = card.Y + (card.Height - (oneLine ? lineH : lineH * 2 + 2)) / 2;
            DrawFittedText(b, snap.DisplayName, Game1.smallFont, new Vector2(tx, nameY), maxW, new Color(68, 32, 14));
            if (oneLine)
                continue;
            string stripSub = i < _childStripSubs.Count ? _childStripSubs[i] : snap.StageSubtitle;
            DrawFittedText(b, stripSub, Game1.smallFont, new Vector2(tx, nameY + lineH + 2), maxW, new Color(102, 70, 38));
        }
    }

    private void DrawEmptyFamilyView(SpriteBatch b)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _bodyRect.X, _bodyRect.Y, _bodyRect.Width, _bodyRect.Height,
            new Color(250, 240, 218), 1f, drawShadow: false);

        string title = I18n.Get("grown_child.family_hub.empty_title");
        string desc = Game1.parseText(I18n.Get("grown_child.family_hub.empty_body"), Game1.smallFont, _bodyRect.Width - 72);
        DrawFittedText(b, title, Game1.dialogueFont, new Vector2(_bodyRect.X + 36, _bodyRect.Y + 40), _bodyRect.Width - 72f, new Color(76, 38, 16), 0.90f);
        GrownChildUiText.Draw(b, desc, Game1.smallFont, new Vector2(_bodyRect.X + 36, _bodyRect.Y + 100), Game1.textColor);
    }

    private void DrawVanillaChildView(SpriteBatch b, FamilyChildSnapshot snap)
    {
        // Left card: Sprite, stage, age
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _leftPanelRect.X, _leftPanelRect.Y, _leftPanelRect.Width, _leftPanelRect.Height,
            new Color(248, 236, 208), 1f, drawShadow: false);

        int cx = _leftPanelRect.Center.X;
        Rectangle spriteBox = new(cx - 56, _leftPanelRect.Y + 24, 112, 128);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            spriteBox.X, spriteBox.Y, spriteBox.Width, spriteBox.Height,
            new Color(255, 248, 230), 1f, drawShadow: false);

        if (snap.VanillaChild?.Sprite?.Texture != null)
        {
            var sp = snap.VanillaChild.Sprite;
            Rectangle src = new(0, 0, Math.Max(16, sp.SpriteWidth), Math.Max(16, sp.SpriteHeight));
            float scale = Math.Min((spriteBox.Width - 20f) / src.Width, (spriteBox.Height - 20f) / src.Height);
            int dw = (int)Math.Round(src.Width * scale);
            int dh = (int)Math.Round(src.Height * scale);
            b.Draw(sp.Texture, new Rectangle(spriteBox.X + (spriteBox.Width - dw) / 2, spriteBox.Y + (spriteBox.Height - dh) / 2, dw, dh), src, Color.White);
        }

        float lMaxW = _leftPanelRect.Width - 32f;
        int ly = spriteBox.Bottom + 16;
        DrawCenteredFittedText(b, snap.DisplayName, Game1.dialogueFont, cx, ly, lMaxW, new Color(72, 34, 14), 0.86f);
        ly += 44;
        DrawCenteredFittedText(b, snap.VanillaStageName, Game1.smallFont, cx, ly, lMaxW, new Color(88, 56, 26), 0.90f);
        ly += 30;
        string ageLine = I18n.Get("grown_child.family_hub.vanilla_age_days", new { days = snap.DaysOld.ToString() });
        DrawCenteredFittedText(b, ageLine, Game1.smallFont, cx, ly, lMaxW, Game1.textColor, 0.88f);

        // Right card: Growth progress bar + "What's Next?" guide + Tip
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _rightPanelRect.X, _rightPanelRect.Y, _rightPanelRect.Width, _rightPanelRect.Height,
            new Color(252, 242, 218), 1f, drawShadow: false);

        int rx = _rightPanelRect.X + 20;
        int rw = _rightPanelRect.Width - 40;
        int ry = _rightPanelRect.Y + 18;

        DrawFittedText(b, I18n.Get("grown_child.family_hub.growth_progress_title"), Game1.smallFont, new Vector2(rx, ry), rw, new Color(76, 38, 16), 0.92f);
        ry += 30;
        DrawFittedText(b, snap.VanillaProgressText, Game1.smallFont, new Vector2(rx, ry), rw, Game1.textColor, 0.86f);
        ry += 30;

        Rectangle bar = new(rx, ry, rw, 22);
        b.Draw(Game1.staminaRect, new Rectangle(bar.X - 2, bar.Y - 2, bar.Width + 4, bar.Height + 4), new Color(92, 58, 28));
        b.Draw(Game1.staminaRect, bar, new Color(224, 206, 174));
        int totalRequiredDays = 55 + Math.Max(1, snap.RequiredToddlerDays);
        float pct = snap.DaysUntilGrowth <= 0 ? 1f : Math.Clamp((float)snap.DaysOld / totalRequiredDays, 0.04f, 0.98f);
        int fillW = (int)Math.Round(bar.Width * pct);
        if (fillW > 0)
            b.Draw(Game1.staminaRect, new Rectangle(bar.X, bar.Y, fillW, bar.Height), snap.DaysUntilGrowth <= 0 ? new Color(218, 168, 42) : new Color(86, 168, 72));

        ry = bar.Bottom + 22;
        DrawFittedText(b, I18n.Get("grown_child.family_hub.whats_next_title"), Game1.smallFont, new Vector2(rx, ry), rw, new Color(76, 38, 16), 0.92f);
        ry += 30;

        string wrappedGuide = Game1.parseText(snap.NextStepGuidance, Game1.smallFont, rw);
        int guideAvailH = Math.Max(44, (_rightPanelRect.Bottom - ry - 72));
        DrawWrappedClipped(b, wrappedGuide, Game1.smallFont, new Vector2(rx, ry), guideAvailH, Game1.textColor, 0.86f);
        int guideUsedH = Math.Min(guideAvailH, (int)Math.Ceiling(Game1.smallFont.MeasureString(wrappedGuide).Y));
        ry += guideUsedH + 14;

        int tipAvailH = _rightPanelRect.Bottom - ry - 14;
        if (tipAvailH >= 28)
        {
            b.Draw(Game1.staminaRect, new Rectangle(rx, ry - 6, rw, 2), new Color(186, 152, 108));
            string wrappedTip = Game1.parseText(snap.VanillaTipText, Game1.smallFont, rw);
            DrawWrappedClipped(b, wrappedTip, Game1.smallFont, new Vector2(rx, ry + 4), tipAvailH, new Color(96, 64, 34), 0.84f);
        }

        // v9.0.1 Growth safety net button ("Customize and grow up now" / "Reactivate growth")
        if (_btnVanillaGrowth != Rectangle.Empty && !string.IsNullOrEmpty(_lblVanillaGrowth))
        {
            Color tint = _vanillaGrowthMode == "grow_now" ? new Color(255, 224, 152) : new Color(204, 238, 194);
            DrawNativeButton(b, _btnVanillaGrowth, _lblVanillaGrowth, tint, true, Game1.getMouseX(true), Game1.getMouseY(true));
        }
    }

    private void DrawSubTabs(SpriteBatch b, int mx, int my)
    {
        DrawTabButton(b, _tabOverviewBtn, _lblTabOverview, _activeTab == FamilyHubTab.Overview, mx, my);
        DrawTabButton(b, _tabSavingsBtn, _lblTabSavings, _activeTab == FamilyHubTab.Savings, mx, my);
        DrawTabButton(b, _tabScheduleBtn, _lblTabSchedule, _activeTab == FamilyHubTab.Schedule, mx, my);
        if (_tabEmpireBtn != Rectangle.Empty)
            DrawTabButton(b, _tabEmpireBtn, _lblTabEmpire, _activeTab == FamilyHubTab.Empire, mx, my);
    }

    private string? DrawFamilyEmpireTab(SpriteBatch b, int mx, int my)
    {
        string? hoveredTip = null;

        // 1. Consolidated Family KPI Header (roomy 74-82px, crisp 0.90f-1.0f typography, 0 per-frame GC)
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _empireHeaderRect.X, _empireHeaderRect.Y, _empireHeaderRect.Width, _empireHeaderRect.Height,
            new Color(246, 232, 198), 1f, drawShadow: false);

        DrawEmpireKpiPill(b, _empireKpiRects[0], _empireKpiLabels[0], _empireKpiValues[0], new Color(224, 240, 224));
        DrawEmpireKpiPill(b, _empireKpiRects[1], _empireKpiLabels[1], _empireKpiValues[1], new Color(252, 238, 188));
        DrawEmpireKpiPill(b, _empireKpiRects[2], _empireKpiLabels[2], _empireKpiValues[2], new Color(236, 224, 246));
        DrawEmpireKpiPill(b, _empireKpiRects[3], _empireKpiLabels[3], _empireKpiValues[3], new Color(214, 234, 248));

        for (int k = 0; k < 4; k++)
        {
            if (_empireKpiRects[k].Contains(mx, my))
                hoveredTip = _empireKpiTips[k];
        }

        // 2. Spacious Scrollable Branch Cards (crisp 1.0f Stardew typography, 0 per-frame string allocations!)
        for (int i = 0; i < _empireCards.Count; i++)
        {
            var card = _empireCards[i];
            bool isSelectedChild = card.SnapshotIndex == _selectedIndex;

            Color cardTint = isSelectedChild ? new Color(255, 244, 208) : new Color(248, 238, 214);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                card.CardRect.X, card.CardRect.Y, card.CardRect.Width, card.CardRect.Height,
                cardTint, 1f, drawShadow: false);
            if (isSelectedChild)
            {
                // v9.0.0 Hotfix: subtle gold border on the branch of the child selected in the top strip
                Rectangle cr = card.CardRect;
                Color gold = new Color(212, 164, 40) * 0.85f;
                b.Draw(Game1.staminaRect, new Rectangle(cr.X + 4, cr.Y + 4, cr.Width - 8, 2), gold);
                b.Draw(Game1.staminaRect, new Rectangle(cr.X + 4, cr.Bottom - 6, cr.Width - 8, 2), gold);
                b.Draw(Game1.staminaRect, new Rectangle(cr.X + 4, cr.Y + 4, 2, cr.Height - 8), gold);
                b.Draw(Game1.staminaRect, new Rectangle(cr.Right - 6, cr.Y + 4, 2, cr.Height - 8), gold);
            }

            int cx = card.CardRect.X + 16;
            int innerW = card.CardRect.Width - 32;

            // Row 1: Name + Career | Location | Engine Badge (Live vs 60 FPS Offscreen)
            b.Draw(Game1.staminaRect, card.BadgeRect, card.IsRealtimeMode ? new Color(56, 134, 72) * 0.90f : new Color(58, 102, 148) * 0.90f);
            DrawCenteredFittedText(b, card.ModeBadgeLabel, Game1.smallFont, card.BadgeRect.Center.X, card.BadgeRect.Y + 2, card.BadgeRect.Width - 12, Color.White, 0.90f);
            if (card.BadgeRect.Contains(mx, my))
                hoveredTip = card.IsRealtimeMode ? _tipEngineLive : _tipEngineOffscreen;

            DrawFittedText(b, card.TitleLine, Game1.smallFont, new Vector2(cx, card.RowTitleY), Math.Max(140f, innerW - card.BadgeRect.Width - 14), new Color(72, 34, 14), 0.92f);

            // Row 2: Expansion Level & Act 3 Status + Bounds + Individual Savings
            DrawFittedText(b, card.MetaLine, Game1.smallFont, new Vector2(cx, card.RowMetaY), innerW, Game1.textColor, 0.90f);

            // Row 3: Materials & Buildings Summary
            DrawFittedText(b, card.ResourcesLine, Game1.smallFont, new Vector2(cx, card.RowResourcesY), innerW, new Color(86, 56, 32), 0.88f);

            // Row 4: Next Build Forecast (pre-wrapped up to 2 crisp 1.0f lines; amber warning if no space)
            Color forecastColor = card.ForecastIsWarning ? new Color(172, 92, 12) : new Color(42, 82, 118);
            GrownChildUiText.Draw(b, card.WrappedForecast, Game1.smallFont, new Vector2(cx, card.RowForecastY), forecastColor, 1.0f);

            // Row 4B (v9.0): Gold / Wood / Stone micro-bars for the next build (soft green once a resource is complete)
            for (int k = 0; k < card.BarCount; k++)
            {
                Rectangle bar = card.BarRects[k];
                b.Draw(Game1.staminaRect, new Rectangle(bar.X - 1, bar.Y - 1, bar.Width + 2, bar.Height + 2), new Color(120, 86, 48));
                b.Draw(Game1.staminaRect, bar, new Color(232, 216, 186));
                if (card.BarFillRects[k] != Rectangle.Empty)
                    b.Draw(Game1.staminaRect, card.BarFillRects[k], card.BarDone[k] ? new Color(132, 200, 118) : new Color(226, 178, 72));
                GrownChildUiText.Draw(b, card.BarLabels[k], Game1.smallFont, card.BarTextPos[k], card.BarDone[k] ? new Color(30, 90, 30) : new Color(56, 32, 12), 1.0f);
            }

            // Row 5: Live Production Telemetry (pre-wrapped up to 2 crisp 1.0f lines)
            GrownChildUiText.Draw(b, card.WrappedProduction, Game1.smallFont, new Vector2(cx, card.RowProductionY), new Color(46, 90, 38), 1.0f);

            // Row 6 (1 or 2 tidy rows): Crisp 38-42px Quick Action Buttons
            if (card.BtnView != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnView, _lblEmpView, new Color(214, 232, 250), false, mx, my);
                if (card.BtnView.Contains(mx, my)) hoveredTip = _tipBtnView;
            }
            if (card.BtnTasks != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnTasks, _lblEmpTasks, new Color(238, 224, 248), false, mx, my);
                if (card.BtnTasks.Contains(mx, my)) hoveredTip = _tipBtnTasks;
            }
            if (card.BtnDonate != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnDonate, _lblEmpDonate, new Color(250, 232, 190), false, mx, my);
                if (card.BtnDonate.Contains(mx, my)) hoveredTip = _tipBtnDonate;
            }
            if (card.BtnTerritory != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnTerritory, _lblEmpTerritory, new Color(194, 232, 246), false, mx, my);
                if (card.BtnTerritory.Contains(mx, my)) hoveredTip = _tipTerritory;
            }
            if (card.BtnClearMode != Rectangle.Empty)
            {
                string clearLbl = card.ClearEntireReachableMap ? _lblEmpClearFullMap : _lblEmpClearZones;
                Color clearTint = card.ClearEntireReachableMap ? new Color(196, 240, 186) : new Color(224, 236, 244);
                DrawNativeButton(b, card.BtnClearMode, clearLbl, clearTint, card.ClearEntireReachableMap, mx, my);
                if (card.BtnClearMode.Contains(mx, my))
                    hoveredTip = card.ClearEntireReachableMap ? _tipEmpClearFullMap : _tipEmpClearZones;
            }
            if (card.BtnMove != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnMove, _lblEmpMove, new Color(214, 236, 206), false, mx, my);
                if (card.BtnMove.Contains(mx, my)) hoveredTip = string.IsNullOrEmpty(card.TipMove) ? _tipMoveBuilding : card.TipMove;
            }
            if (card.BtnExpand != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnExpand, _lblEmpExpand, new Color(255, 224, 146), true, mx, my);
                if (card.BtnExpand.Contains(mx, my)) hoveredTip = _tipEmpExpand;
            }
            if (card.BtnManageRanch != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnManageRanch, _lblEmpManageRanch, new Color(255, 218, 152), true, mx, my);
                if (card.BtnManageRanch.Contains(mx, my)) hoveredTip = _tipBtnManageRanch;
            }
            if (card.BtnNameBranch != Rectangle.Empty)
            {
                DrawNativeButton(b, card.BtnNameBranch, _lblEmpNameBranch, new Color(236, 228, 200), false, mx, my);
                if (card.BtnNameBranch.Contains(mx, my)) hoveredTip = _tipBtnNameBranch;
            }
        }

        // Scroll arrows + compact branch index indicator when 2+ branches require scrolling
        int maxEmpScroll = Math.Max(0, _empireTotalBranches - _visibleEmpireCards);
        if (maxEmpScroll > 0)
        {
            if (_empireScrollUpBtn != Rectangle.Empty && _empireScrollOffset > 0)
                DrawScrollArrow(b, _empireScrollUpBtn, UpArrowSrc, mx, my);
            if (!string.IsNullOrEmpty(_empirePageCounter) && _empireScrollUpBtn != Rectangle.Empty && _empireScrollDownBtn != Rectangle.Empty)
            {
                int midY = (_empireScrollUpBtn.Bottom + _empireScrollDownBtn.Y) / 2 - 12;
                DrawCenteredFittedText(b, _empirePageCounter, Game1.smallFont, _empireScrollUpBtn.Center.X, midY, 44f, new Color(86, 54, 26), 0.88f);
            }
            if (_empireScrollDownBtn != Rectangle.Empty && _empireScrollOffset < maxEmpScroll)
                DrawScrollArrow(b, _empireScrollDownBtn, DownArrowSrc, mx, my);
        }

        return hoveredTip;
    }

    private static void DrawEmpireKpiPill(SpriteBatch b, Rectangle rect, string label, string value, Color tint)
    {
        b.Draw(Game1.staminaRect, rect, tint * 0.88f);
        b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Bottom - 2, rect.Width, 2), new Color(156, 126, 86) * 0.45f);
        DrawCenteredFittedText(b, label, Game1.smallFont, rect.Center.X, rect.Y + 4, rect.Width - 12, new Color(92, 58, 28), 0.88f);
        DrawCenteredFittedText(b, value, Game1.smallFont, rect.Center.X, rect.Y + Math.Max(28, rect.Height - 31), rect.Width - 12, new Color(52, 24, 10), 0.90f);
    }

    private string? DrawGrownOverviewTab(SpriteBatch b, FamilyChildSnapshot snap, int mx, int my)
    {
        string? hoveredTip = null;
        // Left Panel: Portrait + Identity Card + Hearts
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _leftPanelRect.X, _leftPanelRect.Y, _leftPanelRect.Width, _leftPanelRect.Height,
            new Color(248, 236, 208), 1f, drawShadow: false);

        int lx = _leftPanelRect.X + 16;
        float lw = Math.Max(120f, _leftPanelRect.Width - 32f);
        int ly = _leftPanelRect.Y + 14;

        Rectangle pFrame = new(lx, ly, 76, 76);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), pFrame.X, pFrame.Y, pFrame.Width, pFrame.Height, Color.White, 1f, drawShadow: false);
        if (_portraitCache.TryGetValue(snap.Key, out var tex) && tex != null && !tex.IsDisposed)
        {
            Rectangle src = tex.Width >= 128 ? new Rectangle(64, 0, 64, 64) : new Rectangle(0, 0, 64, 64);
            b.Draw(tex, new Rectangle(pFrame.X + 6, pFrame.Y + 6, 64, 64), src, Color.White);
        }

        int tx = pFrame.Right + 12;
        float tw = Math.Max(80f, _leftPanelRect.Right - tx - 14f);
        // v9.0.0 Crisp typography: every header line at 1.0 inside the 76 px portrait height (truncated, never shrunk)
        int hdrLineH = Game1.smallFont.LineSpacing;
        if (tw < 250f && snap.Profile != null && hdrLineH > 28)
        {
            // Narrow card with a tall font: name and "career (n/4)", which is all the portrait's height allows
            DrawFittedText(b, snap.DisplayName, Game1.smallFont, new Vector2(tx, ly + 2), tw, new Color(72, 34, 14));
            DrawFittedText(b, _ovHeaderSub, Game1.smallFont, new Vector2(tx, ly + 2 + hdrLineH), tw, new Color(96, 64, 34));
        }
        else if (tw < 250f && snap.Profile != null)
        {
            // Narrow card: 3 smallFont lines (name / career / stage) stacked inside the portrait height
            DrawFittedText(b, snap.DisplayName, Game1.smallFont, new Vector2(tx, ly + 2), tw, new Color(72, 34, 14));
            DrawFittedText(b, snap.CareerDisplay, Game1.smallFont, new Vector2(tx, ly + 2 + hdrLineH), tw, new Color(96, 64, 34));
            DrawFittedText(b, _ovStagePart, Game1.smallFont, new Vector2(tx, ly + 2 + hdrLineH * 2), tw, new Color(112, 78, 44));
        }
        else
        {
            // The Korean letters fill their whole line: the name goes up a little to leave the second line free
            DrawFittedText(b, snap.DisplayName, Game1.dialogueFont, new Vector2(tx, ly + (IsKorean ? -6 : 2)), tw, new Color(72, 34, 14));
            DrawFittedText(b, _ovHeaderSub, Game1.smallFont, new Vector2(tx, ly + 76 - hdrLineH), tw, new Color(96, 64, 34));
        }

        // v9.0 Career badge: native mini-sprite on the portrait corner (parsnip / egg / fish / star)
        if (_careerBadgeRect != Rectangle.Empty && _careerBadgeIcon.IsValid)
        {
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), _careerBadgeRect.X, _careerBadgeRect.Y, _careerBadgeRect.Width, _careerBadgeRect.Height, new Color(255, 244, 214), 1f, drawShadow: false);
            _careerBadgeIcon.DrawFitted(b, new Rectangle(_careerBadgeRect.X + 4, _careerBadgeRect.Y + 4, _careerBadgeRect.Width - 8, _careerBadgeRect.Height - 8), Color.White);
            if (_careerBadgeRect.Contains(mx, my))
                hoveredTip = _tipCareerBadge;
        }

        // Hearts row (10 standard hearts, or up to 14 if modded)
        int heartY = pFrame.Bottom + 10;
        int maxHearts = Math.Clamp(snap.FriendshipHearts, 10, 14);
        int heartStep = Math.Min(22, Math.Max(14, (_leftPanelRect.Width - 36) / maxHearts));
        for (int h = 0; h < maxHearts; h++)
        {
            Rectangle hSrc = h < snap.FriendshipHearts ? HeartFullSrc : HeartEmptySrc;
            b.Draw(Game1.mouseCursors, new Vector2(lx + h * heartStep, heartY), hSrc, Color.White, 0f, Vector2.Zero, 2.2f, SpriteEffects.None, 0.9f);
        }

        int metaY = heartY + 24;

        // v9.0 Milestone medal showcase: dimmed while pending, bright once achieved, tooltip on hover
        if (_hasMedalRow)
        {
            for (int i = 0; i < MedalCount; i++)
            {
                Rectangle mr = _medalRects[i];
                bool done = _medalDone[i];
                b.Draw(Game1.staminaRect, mr, done ? new Color(255, 232, 150) * 0.85f : new Color(120, 96, 70) * 0.18f);
                _medalIcons[i].DrawFitted(b, new Rectangle(mr.X + 2, mr.Y + 2, mr.Width - 4, mr.Height - 4), done ? Color.White : Color.Black * 0.25f);
                if (mr.Contains(mx, my))
                    hoveredTip = _medalTips[i];
            }
            metaY = _medalRects[0].Bottom + 8;
        }

        int metaRows = 4 + (snap.Profile != null ? 1 : 0) + (snap.Profile?.IsIndependent == true ? 1 : 0);
        int metaAvailH = Math.Max(_hasMedalRow ? 80 : 108, _leftPanelRect.Bottom - metaY - 8);
        // v9.0.0 Crisp typography: rows at 1.0 with >= 1 line of spacing (30-34 px when the card allows it); a row
        // that would not fully fit is skipped instead of shrinking every row.
        int metaLineH = Game1.smallFont.LineSpacing;
        int stepMinY = metaLineH + 1;
        // A long cave style ("Vanguard (Melee)") takes two lines when every other row still fits underneath
        bool foldCave = metaAvailH >= (metaRows + 1) * stepMinY;
        int stepY = Math.Clamp(metaAvailH / Math.Max(1, metaRows + (foldCave ? 1 : 0)), stepMinY, Math.Max(34, stepMinY));
        int metaBottom = _leftPanelRect.Bottom - FrameThickness + 4;

        DrawMetaRow(b, _ovMetaPersonality, lx, ref metaY, lw, Game1.textColor, stepY, metaBottom);
        if (foldCave)
            DrawFoldingRow(b, _ovMetaCave, lx, ref metaY, lw, Game1.textColor, stepY, metaBottom);
        else
            DrawMetaRow(b, _ovMetaCave, lx, ref metaY, lw, Game1.textColor, stepY, metaBottom);
        DrawMetaRow(b, _ovMetaBirthday, lx, ref metaY, lw, Game1.textColor, stepY, metaBottom);
        DrawMetaRow(b, _ovMetaRomance, lx, ref metaY, lw, new Color(118, 52, 68), stepY, metaBottom);
        if (snap.Profile != null)
            DrawMetaRow(b, _ovMetaSavings, lx, ref metaY, lw, new Color(56, 98, 28), stepY, metaBottom);
        if (snap.Profile != null && snap.Profile.IsIndependent)
            DrawMetaRow(b, _ovMetaTerritory, lx, ref metaY, lw, new Color(46, 86, 118), stepY, metaBottom);

        // Right Panel: Radar / "What's Next?" / Home, Work & Backpack Summary (see LayoutOverviewCards)
        int ovLineH = Game1.smallFont.LineSpacing;
        Rectangle radarRect = _ovRadarRect;
        Rectangle guideRect = _ovGuideRect;
        Rectangle summaryRect = _ovSummaryRect;

        // Card 1: Live Radar
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), radarRect.X, radarRect.Y, radarRect.Width, radarRect.Height, new Color(242, 248, 232), 1f, drawShadow: false);
        int rx = radarRect.X + 14;
        float rw = Math.Max(140f, radarRect.Width - 28f);
        int rStepMin = ovLineH + 1;
        int rStep = Math.Clamp((radarRect.Height - 16) / 3, rStepMin, Math.Max(32, rStepMin));
        int radarTextY = radarRect.Y + CardTextTop;
        DrawFittedText(b, _ovRadarTitle, Game1.smallFont, new Vector2(rx, radarTextY), rw, new Color(42, 86, 36));
        DrawFittedText(b, _ovLocLine, Game1.smallFont, new Vector2(rx, radarTextY + rStep), rw, Game1.textColor);
        DrawFittedText(b, _ovActLine, Game1.smallFont, new Vector2(rx, radarTextY + rStep * 2), rw, new Color(76, 52, 28));

        // Card 2: Smart "What's Next?" Guide (pre-wrapped on layout, 1.0; extra lines end cleanly with "...")
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), guideRect.X, guideRect.Y, guideRect.Width, guideRect.Height, new Color(255, 244, 206), 1f, drawShadow: false);
        DrawFittedText(b, _ovWhatsNextTitle, Game1.smallFont, new Vector2(rx, guideRect.Y + CardTextTop), rw, new Color(108, 56, 16));
        int guideTextY = guideRect.Y + GuideTextTop;
        DrawWrappedClipped(b, _ovWrappedGuide, Game1.smallFont, new Vector2(rx, guideTextY), guideRect.Bottom - guideTextY - 8, Game1.textColor);

        // Card 3: Home, Work, Modular Backpack & Live Production Summary (0 overlap, full-width Backpack row!)
        if (summaryRect != Rectangle.Empty)
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), summaryRect.X, summaryRect.Y, summaryRect.Width, summaryRect.Height, new Color(252, 244, 224), 1f, drawShadow: false);
        int sy = summaryRect.Y + CardTextTop;

        string expansionColText = _ovExpansionColText;
        string bagLine = _ovBagLine;
        string prodLine = _ovProdLine;

        // v9.0.0 Crisp typography: every summary row at 1.0 (the old 0.70 row cap is gone). Two columns only while
        // both columns fit at 1.0 with >= 20 px of clear space between them; otherwise the rows stack full-width in
        // priority order and any row that would not fully fit is skipped.
        const float ShadowReserve = 4f;
        int sumBottom = summaryRect.Bottom - 8;
        int sStep = ovLineH + 4;
        float colTextW = SummaryColumnWidth(rw);
        float colW = colTextW + ShadowReserve;

        if (summaryRect == Rectangle.Empty)
        {
            // Low screen: the guide took this room (the Savings tab shows these same rows)
        }
        else if (_ovSummaryTwoColumns)
        {
            float col2X = rx + colW + SummaryColumnGap;

            // Subtle vertical column divider across the top 2 split rows
            b.Draw(Game1.staminaRect, new Rectangle((int)(rx + colW + SummaryColumnGap / 2f), sy + 2, 1, sStep * 2 - 4), new Color(188, 158, 114) * 0.45f);

            // Row 1 & 2 (2 columns): Home & Decor on left, Expansion & Work on right
            DrawFittedText(b, snap.HomeSummaryText, Game1.smallFont, new Vector2(rx, sy), colTextW, Game1.textColor);
            DrawFittedText(b, snap.DecorSummaryText, Game1.smallFont, new Vector2(rx, sy + sStep), colTextW, new Color(86, 56, 28));
            if (!string.IsNullOrEmpty(expansionColText))
            {
                DrawFittedText(b, expansionColText, Game1.smallFont, new Vector2(col2X, sy), colTextW, new Color(46, 86, 118));
                DrawFittedText(b, snap.WorkSummaryText, Game1.smallFont, new Vector2(col2X, sy + sStep), colTextW, Game1.textColor);
            }
            else
            {
                DrawFittedText(b, snap.WorkSummaryText, Game1.smallFont, new Vector2(col2X, sy), colTextW, Game1.textColor);
            }

            // Rows 3-4 (full width): Modular Backpack, then Live Production when active
            int fy = sy + sStep * 2;
            DrawMetaRow(b, bagLine, rx, ref fy, rw - ShadowReserve, new Color(46, 86, 58), sStep, sumBottom);
            DrawMetaRow(b, prodLine, rx, ref fy, rw - ShadowReserve, new Color(46, 90, 38), sStep, sumBottom);
        }
        else
        {
            int fy = sy;
            DrawMetaRow(b, snap.HomeSummaryText, rx, ref fy, rw - ShadowReserve, Game1.textColor, sStep, sumBottom);
            DrawMetaRow(b, snap.WorkSummaryText, rx, ref fy, rw - ShadowReserve, Game1.textColor, sStep, sumBottom);
            DrawMetaRow(b, bagLine, rx, ref fy, rw - ShadowReserve, new Color(46, 86, 58), sStep, sumBottom);
            DrawMetaRow(b, expansionColText, rx, ref fy, rw - ShadowReserve, new Color(46, 86, 118), sStep, sumBottom);
            DrawMetaRow(b, snap.DecorSummaryText, rx, ref fy, rw - ShadowReserve, new Color(86, 56, 28), sStep, sumBottom);
            DrawMetaRow(b, prodLine, rx, ref fy, rw - ShadowReserve, new Color(46, 90, 38), sStep, sumBottom);
        }

        // Quick-Action Buttons Bar (labels + v9.0 tooltips cached on layout)
        if (_btnMilestone != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnMilestone, _milestoneBtnLabel, new Color(255, 224, 152), true, mx, my);
            if (_btnMilestone.Contains(mx, my)) hoveredTip = _tipMilestone;
        }
        if (_btnLend != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnLend, _lblLend, new Color(214, 240, 255), true, mx, my);
            if (_btnLend.Contains(mx, my)) hoveredTip = _tipLend;
        }
        if (_btnZoneOrRanch != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnZoneOrRanch, _lblZone, new Color(204, 238, 194), false, mx, my);
            if (_btnZoneOrRanch.Contains(mx, my)) hoveredTip = _tipZone;
        }
        if (_btnTerritory != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnTerritory, _lblTerritory, new Color(194, 232, 246), false, mx, my);
            if (_btnTerritory.Contains(mx, my)) hoveredTip = _tipTerritory;
        }
        if (_btnMoveBuilding != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnMoveBuilding, _lblMoveBuilding, new Color(214, 236, 206), false, mx, my);
            if (_btnMoveBuilding.Contains(mx, my)) hoveredTip = _tipMoveBuilding;
        }
        if (_btnOldCottage != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnOldCottage, _lblOldCottage, new Color(236, 214, 196), false, mx, my);
            if (_btnOldCottage.Contains(mx, my)) hoveredTip = _tipOldCottage;
        }
        if (_btnTravel != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnTravel, _lblTravel, _travelLocked ? new Color(176, 176, 176) : new Color(222, 226, 250), false, mx, my);
            if (_btnTravel.Contains(mx, my)) hoveredTip = _tipTravel;
        }
        if (_btnSwitchCareer != Rectangle.Empty)
        {
            bool careerLocked = !string.IsNullOrEmpty(_switchCareerLockReasonKey);
            DrawNativeButton(b, _btnSwitchCareer, _lblSwitchCareer, careerLocked ? new Color(176, 176, 176) : new Color(246, 230, 190), false, mx, my);
            if (_btnSwitchCareer.Contains(mx, my)) hoveredTip = careerLocked ? _tipSwitchCareerLocked : _tipSwitchCareer;
        }
        if (_btnEditAppearance != Rectangle.Empty)
        {
            DrawNativeButton(b, _btnEditAppearance, _lblEditAppearance, new Color(224, 240, 210), false, mx, my);
            if (_btnEditAppearance.Contains(mx, my)) hoveredTip = _tipEditAppearance;
        }

        return hoveredTip;
    }

    private void DrawGrownSavingsTab(SpriteBatch b, FamilyChildSnapshot snap, int mx, int my)
    {
        var profile = snap.Profile!;

        // Left: Golden Savings Card + Next Goal Bar + Totals
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _leftPanelRect.X, _leftPanelRect.Y, _leftPanelRect.Width, _leftPanelRect.Height,
            new Color(246, 232, 206), 1f, drawShadow: false);

        int pad = 14;
        int lx = _leftPanelRect.X + pad;
        int lw = _leftPanelRect.Width - pad * 2;

        // Card, from top to bottom and always inside its frame: label, gold in the middle, totals (and the loan)
        const int CardInset = FrameThickness + 2;
        int lineH = Game1.smallFont.LineSpacing;
        int goldH = Game1.dialogueFont.LineSpacing;
        float cardW = Math.Max(120f, lw - 28f);
        string earnedSpent = FoldAtBars(I18n.Get("grown_child.ledger.earned_spent", new
        {
            earned = profile.TotalGoldEarned.ToString("N0"),
            spent = profile.TotalGoldSpent.ToString("N0")
        }), cardW);
        int earnedLines = CountLines(earnedSpent);
        int totalLines = earnedLines + (profile.LoanOwedToParentGold > 0 ? 1 : 0);
        int minSavingsH = CardInset * 2 + lineH * (1 + totalLines) + goldH;
        int savingsH = Math.Clamp((int)(_leftPanelRect.Height * 0.42f), minSavingsH, Math.Max(168, minSavingsH));

        Rectangle savingsCard = new(lx, _leftPanelRect.Y + 12, lw, savingsH);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            savingsCard.X, savingsCard.Y, savingsCard.Width, savingsCard.Height,
            new Color(255, 240, 186), 1f, drawShadow: false);

        int labelY = savingsCard.Y + CardInset;
        int totalsY = savingsCard.Bottom - CardInset - lineH * totalLines;
        int goldY = labelY + lineH + Math.Max(0, (totalsY - labelY - lineH - goldH) / 2);
        DrawFittedText(b, I18n.Get("grown_child.ledger.savings_label"), Game1.smallFont, new Vector2(savingsCard.X + 14, labelY), cardW, new Color(102, 58, 18), 0.88f);
        GrownChildUiText.Draw(b, $"{profile.SavingsGold:N0}g", Game1.dialogueFont, new Vector2(savingsCard.X + 14, goldY), new Color(68, 92, 24), 1.0f);

        DrawFittedText(b, earnedSpent, Game1.smallFont, new Vector2(savingsCard.X + 14, totalsY), cardW, new Color(88, 56, 28), 0.86f);
        if (profile.LoanOwedToParentGold > 0)
        {
            string loanLine = I18n.Get("grown_child.ledger.loan_owed_line", new { owed = profile.LoanOwedToParentGold.ToString("N0") });
            DrawFittedText(b, loanLine, Game1.smallFont, new Vector2(savingsCard.X + 14, totalsY + lineH * earnedLines), cardW, new Color(148, 56, 26), 0.86f);
        }

        // Next Goal Progress Bar
        ResolveNextGoal(profile, out string goalLabel, out int curVal, out int targetVal, out bool allDone);
        int gy = savingsCard.Bottom + 18;
        DrawFittedText(b, goalLabel, Game1.smallFont, new Vector2(lx + 4, gy), lw - 8f, Game1.textColor, 0.86f);
        Rectangle goalBar = new(lx + 4, gy + lineH + 4, lw - 8, 22);
        b.Draw(Game1.staminaRect, new Rectangle(goalBar.X - 2, goalBar.Y - 2, goalBar.Width + 4, goalBar.Height + 4), new Color(92, 58, 28));
        b.Draw(Game1.staminaRect, goalBar, new Color(224, 206, 174));
        float pct = targetVal > 0 ? Math.Clamp((float)curVal / targetVal, 0f, 1f) : 1f;
        int fillW = (int)Math.Round(goalBar.Width * pct);
        if (fillW > 0)
            b.Draw(Game1.staminaRect, new Rectangle(goalBar.X, goalBar.Y, fillW, goalBar.Height), allDone ? new Color(218, 168, 42) : new Color(86, 168, 72));

        // Summary box below goal bar
        int infoTop = goalBar.Bottom + 16;
        int infoH = _leftPanelRect.Bottom - infoTop - 12;
        if (infoH >= 70)
        {
            Rectangle infoRect = new(lx, infoTop, lw, infoH);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), infoRect.X, infoRect.Y, infoRect.Width, infoRect.Height, new Color(252, 244, 224), 1f, drawShadow: false);
            // Rows at full size; one that would not fully fit is left out instead of stepping on the frame
            int infoStep = Math.Clamp((infoH - FrameThickness * 2) / 3, lineH, lineH + 6);
            int infoY = infoRect.Y + FrameThickness;
            int infoBottom = infoRect.Bottom - FrameThickness + 4;
            DrawMetaRow(b, snap.HomeSummaryText, infoRect.X + 14, ref infoY, infoRect.Width - 28f, Game1.textColor, infoStep, infoBottom);
            DrawFoldingRow(b, snap.WorkSummaryText, infoRect.X + 14, ref infoY, infoRect.Width - 28f, Game1.textColor, infoStep, infoBottom);
            DrawMetaRow(b, snap.DecorSummaryText, infoRect.X + 14, ref infoY, infoRect.Width - 28f, new Color(86, 56, 28), infoStep, infoBottom);
        }

        // Right: Scrollable Transaction History
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _rightPanelRect.X, _rightPanelRect.Y, _rightPanelRect.Width, _rightPanelRect.Height,
            new Color(250, 240, 218), 1f, drawShadow: false);

        int rx = _rightPanelRect.X + 16;
        int ry = _rightPanelRect.Y + FrameThickness + 2;
        float rw = Math.Max(160f, _rightPanelRect.Width - 64f);
        DrawTruncatedText(b, I18n.Get("grown_child.ledger.history_title"), Game1.smallFont, new Vector2(rx, ry), rw, new Color(76, 38, 16));

        string summaryBar = BuildLedgerSummary(profile);
        DrawFittedText(b, summaryBar, Game1.smallFont, new Vector2(rx, ry + lineH + 1), rw, new Color(86, 58, 30), 0.78f);

        int listTop = LedgerListTop(summaryBar);
        b.Draw(Game1.staminaRect, new Rectangle(rx, listTop - 9, _rightPanelRect.Width - 32, 2), new Color(176, 140, 96));

        var entries = profile.RecentLedger;
        if (entries == null || entries.Count == 0)
        {
            string emptyMsg = Game1.parseText(I18n.Get("grown_child.ledger.empty"), Game1.smallFont, _rightPanelRect.Width - 40);
            GrownChildUiText.Draw(b, emptyMsg, Game1.smallFont, new Vector2(rx, listTop + 16), new Color(108, 78, 48));
            return;
        }

        int maxScroll = Math.Max(0, entries.Count - _visibleLedgerRows);
        _ledgerScrollOffset = Math.Clamp(_ledgerScrollOffset, 0, maxScroll);

        int rowH = 40;
        int rowTextDy = Math.Max(0, (rowH - 4 - lineH) / 2 + 1);
        int rowW = _rightPanelRect.Width - (maxScroll > 0 ? 58 : 32);
        for (int i = 0; i < _visibleLedgerRows && (_ledgerScrollOffset + i) < entries.Count; i++)
        {
            var e = entries[_ledgerScrollOffset + i];
            int y = listTop + i * rowH;

            if (i % 2 == 0)
                b.Draw(Game1.staminaRect, new Rectangle(rx - 4, y - 2, rowW + 8, rowH - 4), new Color(236, 220, 188) * 0.65f);

            string dateStr = $"{GetShortSeasonLabel(e.Season)} {e.Day}";
            string detail = string.IsNullOrWhiteSpace(e.DetailText)
                ? I18n.Get($"grown_child.ledger.kind.{e.Kind}")
                : e.DetailText;
            string amountStr = e.DeltaGold >= 0 ? $"+{e.DeltaGold:N0}g" : $"{e.DeltaGold:N0}g";
            string balStr = $"({e.BalanceAfter:N0}g)";
            Color amtColor = string.Equals(e.Kind, "sale_artisan", StringComparison.OrdinalIgnoreCase)
                ? new Color(24, 122, 64)
                : (string.Equals(e.Kind, "estate_build", StringComparison.OrdinalIgnoreCase)
                    ? new Color(168, 74, 24)
                    : (e.DeltaGold >= 0 ? new Color(34, 118, 44) : new Color(156, 48, 36)));

            DrawTruncatedText(b, dateStr, Game1.smallFont, new Vector2(rx, y + rowTextDy), 88f, new Color(106, 74, 42));
            Vector2 amtSz = Game1.smallFont.MeasureString(amountStr);
            Vector2 balSz = Game1.smallFont.MeasureString(balStr);
            float detailX = rx + 92f;
            float balX = (float)Math.Round(rx + rowW - balSz.X);
            float amtX = (float)Math.Round(balX - amtSz.X - 10f);
            // On a narrow page what happened matters more than the balance after it: the balance gives up its place
            bool showBalance = amtX - detailX - 10f >= 130f;
            if (!showBalance)
                amtX = (float)Math.Round(rx + rowW - amtSz.X);
            float detailMaxW = Math.Max(48f, amtX - detailX - 10f);

            DrawTruncatedText(b, detail, Game1.smallFont, new Vector2(detailX, y + rowTextDy), detailMaxW, Game1.textColor);
            GrownChildUiText.Draw(b, amountStr, Game1.smallFont, new Vector2(amtX, y + rowTextDy), amtColor);
            if (showBalance)
                GrownChildUiText.Draw(b, balStr, Game1.smallFont, new Vector2(balX, y + rowTextDy), new Color(110, 82, 52), 1.0f);
        }

        if (maxScroll > 0)
        {
            if (_ledgerScrollOffset > 0) DrawScrollArrow(b, _scrollUpBtn, UpArrowSrc, mx, my);
            if (_ledgerScrollOffset < maxScroll) DrawScrollArrow(b, _scrollDownBtn, DownArrowSrc, mx, my);
        }
    }

    /// <summary>
    /// v9.0.0 Schedule tab layout: clickable agenda rows on the left (pre-truncated at 1.0) and two stacked cards on
    /// the right (selected block detail + coordination tips). All strings are resolved / wrapped here, never in draw().
    /// </summary>
    private void LayoutScheduleTab()
    {
        _scheduleRowRects.Clear();
        _scheduleRowTimeText.Clear();
        _scheduleRowLocText.Clear();
        _scheduleRowActText.Clear();
        _scheduleDetailCard = Rectangle.Empty;
        _scheduleCoordCard = Rectangle.Empty;

        var snap = Selected;
        if (_activeTab != FamilyHubTab.Schedule || snap == null || !snap.IsGrown)
            return;

        if (!string.Equals(_scheduleRowsChildKey, snap.Key, StringComparison.Ordinal))
        {
            _scheduleRowsChildKey = snap.Key;
            _selectedScheduleRowIndex = -1;
        }

        SpriteFont font = Game1.smallFont;
        int lineH = font.LineSpacing;
        _lblScheduleTitle = I18n.Get("grown_child.family_hub.schedule_title");
        _lblScheduleDetailTitle = I18n.Get("grown_child.family_hub.schedule_detail_title");
        _lblCoordTitle = I18n.Get("grown_child.family_hub.coord_title");

        // Left list: header with clean vertical padding, then the rows
        int lx = _leftPanelRect.X + 16;
        int lw = Math.Max(120, _leftPanelRect.Width - 32);
        _scheduleHeaderY = _leftPanelRect.Y + 14;
        _scheduleSeparatorY = _scheduleHeaderY + lineH + 8;
        int listTop = _scheduleSeparatorY + 12;

        var blocks = snap.TodaySchedule;
        int count = blocks.Count;
        int availH = Math.Max(lineH + 12, _leftPanelRect.Bottom - 10 - listTop);
        int minRowH = lineH + 12;
        int maxRowH = Math.Max(48, minRowH);
        _scheduleRowH = Math.Max(minRowH, Math.Min(maxRowH, availH / Math.Max(1, count)));
        _scheduleRowTextDy = Math.Max(2, (_scheduleRowH - 4 - lineH) / 2 + 2);

        float timeW = font.MeasureString("00:00").X;
        for (int i = 0; i < count; i++)
            timeW = Math.Max(timeW, font.MeasureString(blocks[i].TimeLabel ?? string.Empty).X);
        timeW = Math.Min(timeW + 14f, lw * 0.30f);
        _scheduleLocX = (int)Math.Round(lx + timeW);
        float locW = Math.Clamp((lw - timeW) * 0.40f, 90f, 230f);
        _scheduleActX = (int)Math.Round(_scheduleLocX + locW + 10f);
        float actW = Math.Max(40f, _leftPanelRect.Right - 16f - _scheduleActX);

        for (int i = 0; i < count; i++)
        {
            int y = listTop + i * _scheduleRowH;
            if (y + _scheduleRowH > _leftPanelRect.Bottom - 6)
                break;
            var blk = blocks[i];
            _scheduleRowRects.Add(new Rectangle(lx - 6, y, lw + 12, _scheduleRowH - 4));
            _scheduleRowTimeText.Add(TruncateToWidth(blk.TimeLabel ?? string.Empty, font, timeW - 6f));
            _scheduleRowLocText.Add(TruncateToWidth(blk.LocationName ?? string.Empty, font, locW));
            _scheduleRowActText.Add(TruncateToWidth(blk.ActivityText ?? string.Empty, font, actW));
        }

        // Default selection: the block active right now (Game1.timeOfDay), else the first one
        if (_selectedScheduleRowIndex < 0 || _selectedScheduleRowIndex >= count)
        {
            _selectedScheduleRowIndex = count > 0 ? 0 : -1;
            for (int i = 0; i < count; i++)
            {
                if (blocks[i].IsCurrent)
                {
                    _selectedScheduleRowIndex = i;
                    break;
                }
            }
        }

        RebuildScheduleDetailTexts();
    }

    /// <summary>Re-wraps the right-hand cards for the selected agenda row (layout / click time only).</summary>
    private void RebuildScheduleDetailTexts()
    {
        var snap = Selected;
        if (snap == null || !snap.IsGrown || _rightPanelRect.Width <= 0)
            return;

        using var compactLines = CompactLines.Begin();
        SpriteFont font = Game1.smallFont;
        SpriteFont timeFont = Game1.dialogueFont;
        int lineH = font.LineSpacing;
        int textW = Math.Max(60, _rightPanelRect.Width - 32);
        const int CardGap = 10;
        const int PadTop = 14;
        const int PadBottom = 10; // the last line of text already leaves some air of its own under the letters

        var blocks = snap.TodaySchedule;
        FamilyScheduleBlock? blk = _selectedScheduleRowIndex >= 0 && _selectedScheduleRowIndex < blocks.Count
            ? blocks[_selectedScheduleRowIndex]
            : null;

        _scheduleDetailTime = blk?.TimeLabel ?? string.Empty;
        _scheduleDetailLocWrapped = blk != null ? Game1.parseText(blk.LocationName ?? string.Empty, font, textW) : string.Empty;
        _scheduleDetailActWrapped = blk != null ? Game1.parseText(blk.ActivityText ?? string.Empty, font, textW) : string.Empty;
        _scheduleDetailHintWrapped = Game1.parseText(I18n.Get("grown_child.family_hub.schedule_click_hint"), font, textW);

        int locH = string.IsNullOrEmpty(_scheduleDetailLocWrapped) ? 0 : (int)font.MeasureString(_scheduleDetailLocWrapped).Y;
        int actH = string.IsNullOrEmpty(_scheduleDetailActWrapped) ? 0 : (int)font.MeasureString(_scheduleDetailActWrapped).Y;
        int hintH = (int)font.MeasureString(_scheduleDetailHintWrapped).Y;
        int timeH = string.IsNullOrEmpty(_scheduleDetailTime) ? 0 : timeFont.LineSpacing;

        // Coordination tips: this text is the one worth reading in full, so the "click a row" hint makes room for it
        string tipKey = snap.Profile != null && snap.Profile.IsIndependent
            ? $"grown_child.family_hub.coord_body_{GrownChildCareerRegistry.Resolve(snap.Profile).CareerI18nSlug}"
            : "grown_child.family_hub.coord_body_year1";
        _scheduleCoordFull = Game1.parseText(I18n.Get(tipKey, new { childName = snap.DisplayName }), font, textW);
        int coordH = (int)font.MeasureString(_scheduleCoordFull).Y;
        int neededCoordH = PadTop + lineH + 8 + coordH + PadBottom;

        int neededDetailH = PadTop + lineH + 8 + timeH + 4 + locH + 8 + actH + 12 + hintH + PadTop;
        int panelH = _rightPanelRect.Height;
        if (panelH - CardGap - neededDetailH < neededCoordH)
        {
            _scheduleDetailHintWrapped = string.Empty;
            neededDetailH -= 12 + hintH + PadTop - PadBottom;
            hintH = 0;
        }
        int minDetailH = Math.Min(panelH - CardGap - 80, (int)(panelH * 0.40f));
        if (panelH - CardGap - minDetailH < neededCoordH)
            minDetailH = Math.Min(minDetailH, neededDetailH);
        int maxDetailH = Math.Max(minDetailH, (int)(panelH * 0.64f));
        int detailH = Math.Clamp(neededDetailH, Math.Max(80, minDetailH), Math.Max(80, maxDetailH));

        _scheduleDetailCard = new Rectangle(_rightPanelRect.X, _rightPanelRect.Y, _rightPanelRect.Width, detailH);
        _scheduleCoordCard = new Rectangle(_rightPanelRect.X, _scheduleDetailCard.Bottom + CardGap,
            _rightPanelRect.Width, Math.Max(40, _rightPanelRect.Bottom - _scheduleDetailCard.Bottom - CardGap));

        // Detail card rows (activity text is the only part allowed to clip when the card is at its max height)
        _scheduleDetailTitleY = _scheduleDetailCard.Y + PadTop;
        _scheduleDetailTimeY = _scheduleDetailTitleY + lineH + 8;
        _scheduleDetailLocY = _scheduleDetailTimeY + timeH + 4;
        _scheduleDetailActY = _scheduleDetailLocY + locH + 8;
        _scheduleDetailHintY = _scheduleDetailCard.Bottom - (hintH > 0 ? PadTop : PadBottom) - hintH;
        int actRoom = _scheduleDetailHintY - (hintH > 0 ? 10 : 0) - _scheduleDetailActY;
        if (actH > actRoom && !string.IsNullOrEmpty(_scheduleDetailActWrapped))
            _scheduleDetailActWrapped = actRoom >= lineH ? ClipToMaxLines(_scheduleDetailActWrapped, Math.Max(1, actRoom / lineH)) : string.Empty;

        // Coordination card
        _scheduleCoordTitleY = _scheduleCoordCard.Y + PadTop;
        _scheduleCoordBodyY = _scheduleCoordTitleY + lineH + 8;
        int coordRoom = _scheduleCoordCard.Bottom - PadBottom - _scheduleCoordBodyY;
        _scheduleCoordWrapped = coordH > coordRoom
            ? (coordRoom >= lineH ? ClipToMaxLines(_scheduleCoordFull, Math.Max(1, coordRoom / lineH)) : string.Empty)
            : _scheduleCoordFull;
    }

    private void DrawGrownScheduleTab(SpriteBatch b, int mx, int my)
    {
        var snap = Selected;
        if (snap == null)
            return;

        SpriteFont font = Game1.smallFont;
        Color headerCol = new Color(76, 38, 16);

        // Left: chronological agenda (clickable rows)
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _leftPanelRect.X, _leftPanelRect.Y, _leftPanelRect.Width, _leftPanelRect.Height,
            new Color(250, 240, 218), 1f, drawShadow: false);

        int lx = _leftPanelRect.X + 16;
        int lw = Math.Max(120, _leftPanelRect.Width - 32);
        DrawTruncatedText(b, _lblScheduleTitle, font, new Vector2(lx, _scheduleHeaderY), lw, headerCol);
        b.Draw(Game1.staminaRect, new Rectangle(lx, _scheduleSeparatorY, lw, 2), new Color(176, 140, 96));

        var blocks = snap.TodaySchedule;
        Color gold = new Color(214, 164, 64);
        for (int i = 0; i < _scheduleRowRects.Count && i < blocks.Count; i++)
        {
            Rectangle r = _scheduleRowRects[i];
            bool selected = i == _selectedScheduleRowIndex;
            bool hovered = r.Contains(mx, my);
            bool current = blocks[i].IsCurrent;

            Color rowBg;
            if (selected) rowBg = new Color(255, 246, 214);
            else if (current) rowBg = new Color(214, 244, 198) * 0.92f;
            else if (hovered) rowBg = new Color(255, 236, 190) * 0.85f;
            else rowBg = i % 2 == 0 ? new Color(238, 222, 190) * 0.65f : Color.Transparent;
            if (rowBg != Color.Transparent)
                b.Draw(Game1.staminaRect, r, rowBg);
            if (current && selected)
                b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, 4, r.Height), new Color(96, 168, 72));

            if (selected)
            {
                b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, r.Width, 2), gold);
                b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Bottom - 2, r.Width, 2), gold);
                b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, 2, r.Height), gold);
                b.Draw(Game1.staminaRect, new Rectangle(r.Right - 2, r.Y, 2, r.Height), gold);
            }
            else if (hovered)
            {
                b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Bottom - 2, r.Width, 1), gold * 0.6f);
            }

            int ty = r.Y + _scheduleRowTextDy;
            Color timeCol = current ? new Color(36, 98, 34) : new Color(102, 68, 36);
            GrownChildUiText.Draw(b, _scheduleRowTimeText[i], font, Px(lx, ty), timeCol, 1.0f);
            GrownChildUiText.Draw(b, _scheduleRowLocText[i], font, Px(_scheduleLocX, ty), new Color(72, 40, 18), 1.0f);
            GrownChildUiText.Draw(b, _scheduleRowActText[i], font, Px(_scheduleActX, ty), Game1.textColor, 1.0f);
            NoteIfCut(blocks[i].LocationName, _scheduleRowLocText[i], new Vector2(_scheduleLocX, r.Y), _scheduleActX - _scheduleLocX, r.Height);
            NoteIfCut(blocks[i].ActivityText, _scheduleRowActText[i], new Vector2(_scheduleActX, r.Y), r.Right - _scheduleActX, r.Height);
        }

        if (_scheduleDetailCard == Rectangle.Empty)
            return;

        int rx = _rightPanelRect.X + 16;
        int rw = Math.Max(60, _rightPanelRect.Width - 32);

        // Right top: selected block detail
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _scheduleDetailCard.X, _scheduleDetailCard.Y, _scheduleDetailCard.Width, _scheduleDetailCard.Height,
            new Color(252, 242, 214), 1f, drawShadow: false);
        DrawTruncatedText(b, _lblScheduleDetailTitle, font, new Vector2(rx, _scheduleDetailTitleY), rw, headerCol);
        if (!string.IsNullOrEmpty(_scheduleDetailTime))
            GrownChildUiText.Draw(b, _scheduleDetailTime, Game1.dialogueFont, Px(rx, _scheduleDetailTimeY), new Color(36, 98, 34), 1.0f);
        if (!string.IsNullOrEmpty(_scheduleDetailLocWrapped))
            GrownChildUiText.Draw(b, _scheduleDetailLocWrapped, font, Px(rx, _scheduleDetailLocY), new Color(72, 40, 18), 1.0f);
        if (!string.IsNullOrEmpty(_scheduleDetailActWrapped))
            GrownChildUiText.Draw(b, _scheduleDetailActWrapped, font, Px(rx, _scheduleDetailActY), Game1.textColor, 1.0f);
        if (!string.IsNullOrEmpty(_scheduleDetailHintWrapped))
        {
            b.Draw(Game1.staminaRect, new Rectangle(rx, _scheduleDetailHintY - 6, rw, 1), new Color(176, 140, 96) * 0.7f);
            GrownChildUiText.Draw(b, _scheduleDetailHintWrapped, font, Px(rx, _scheduleDetailHintY), new Color(122, 96, 66), 1.0f);
        }

        // Right bottom: how to coordinate with your child
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _scheduleCoordCard.X, _scheduleCoordCard.Y, _scheduleCoordCard.Width, _scheduleCoordCard.Height,
            new Color(248, 236, 208), 1f, drawShadow: false);
        DrawTruncatedText(b, _lblCoordTitle, font, new Vector2(rx, _scheduleCoordTitleY), rw, headerCol);
        if (!string.IsNullOrEmpty(_scheduleCoordWrapped))
        {
            GrownChildUiText.Draw(b, _scheduleCoordWrapped, font, Px(rx, _scheduleCoordBodyY), Game1.textColor, 1.0f);
            NoteIfCut(_scheduleCoordFull, _scheduleCoordWrapped, new Vector2(rx, _scheduleCoordBodyY), rw, _scheduleCoordCard.Bottom - _scheduleCoordBodyY);
        }
    }

    private static void ResolveNextGoal(GrownChildProfile profile, out string label, out int current, out int target, out bool allDone)
    {
        allDone = false;
        current = profile.SavingsGold;

        if (!profile.IsIndependent)
        {
            int daysGrown = Math.Max(0, Game1.Date.TotalDays - profile.GrownOnTotalDay);
            int reqDays = GrownChildIndependenceService.GetConfiguredDaysBeforeIndependence();
            current = Math.Min(daysGrown, reqDays);
            target = Math.Max(1, reqDays);
            label = I18n.Get("grown_child.ledger.goal_cottage_days", new { current = current.ToString(), target = target.ToString() });
            return;
        }

        if (profile.IsRancher
            && !GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Coop", out _, out _, currentTerritoryOnly: false))
        {
            target = GrownChildRanchService.CoopCostGold;
            label = I18n.Get("grown_child.ledger.goal_coop", new { current = Math.Min(current, target).ToString("N0"), target = target.ToString("N0") });
            return;
        }

        if (profile.IsRancher
            && !GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Barn", out _, out _, currentTerritoryOnly: false))
        {
            target = GrownChildRanchService.BarnCostGold;
            label = I18n.Get("grown_child.ledger.goal_barn", new { current = Math.Min(current, target).ToString("N0"), target = target.ToString("N0") });
            return;
        }

        if (!profile.BigCottageUpgraded && profile.Territory?.UsesExistingHouse != true)
        {
            target = GrownChildEconomyService.GetConfiguredBigCottageGoal();
            label = I18n.Get("grown_child.ledger.goal_big_cottage", new { current = Math.Min(current, target).ToString("N0"), target = target.ToString("N0") });
            return;
        }

        if (profile.IsRancher && GrownChildRanchService.TryGetNextRanchUpgrade(profile, out string nextUpgKind, out _, out int upgCost, out _))
        {
            target = upgCost;
            string goalKey = nextUpgKind switch
            {
                "BigCoop" => "grown_child.ledger.goal_big_coop",
                "DeluxeCoop" => "grown_child.ledger.goal_deluxe_coop",
                "BigBarn" => "grown_child.ledger.goal_big_barn",
                _ => "grown_child.ledger.goal_deluxe_barn"
            };
            label = I18n.Get(goalKey, new { current = Math.Min(current, target).ToString("N0"), target = target.ToString("N0") });
            return;
        }

        int decorDone = profile.InstalledDecorStepIds?.Count ?? 0;
        if (decorDone < GrownChildHomeDecorService.TotalDecorSteps)
        {
            current = decorDone;
            target = GrownChildHomeDecorService.TotalDecorSteps;
            label = I18n.Get("grown_child.ledger.goal_decor", new { current = decorDone.ToString(), target = target.ToString() });
            return;
        }

        allDone = true;
        current = 1;
        target = 1;
        label = I18n.Get("grown_child.ledger.goal_all_done");
    }

    private static string ExtractStagePart(string? stageSubtitle, int growthStage)
    {
        if (!string.IsNullOrWhiteSpace(stageSubtitle))
        {
            int dashIdx = stageSubtitle.LastIndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx >= 0 && dashIdx + 3 < stageSubtitle.Length)
                return stageSubtitle.Substring(dashIdx + 3).Trim();
            int emIdx = stageSubtitle.LastIndexOf(" — ", StringComparison.Ordinal);
            if (emIdx >= 0 && emIdx + 3 < stageSubtitle.Length)
                return stageSubtitle.Substring(emIdx + 3).Trim();
            int dotIdx = stageSubtitle.LastIndexOf(" · ", StringComparison.Ordinal);
            if (dotIdx >= 0 && dotIdx + 3 < stageSubtitle.Length)
                return stageSubtitle.Substring(dotIdx + 3).Trim();
        }
        return $"{Math.Clamp(growthStage, 1, 4)}/4";
    }

    private static string GetShortSeasonLabel(string? season)
    {
        string key = (season ?? "spring").ToLowerInvariant() switch
        {
            "summer" => "grown_child.season.summer",
            "fall" => "grown_child.season.fall",
            "winter" => "grown_child.season.winter",
            _ => "grown_child.season.spring"
        };
        string full = I18n.Get(key);
        return full.Length > 3 ? full.Substring(0, 3) : full;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.0.0 Crisp typography: Stardew's bitmap fonts are drawn at exactly 1.0 on PC / Deck (1 px strokes stay
    // sharp). Text that does not fit is truncated cleanly with "..." instead of being shrunk; only narrow
    // (< 640 px, Android) viewports may dip to a 0.90 safety floor. Every text position is snapped to whole pixels.
    // Truncated / clipped strings are cached by (text, width), so steady-state frames allocate nothing.
    // ─────────────────────────────────────────────────────────────────────────
    private static float CrispFloor => Game1.uiViewport.Width < 640 ? 0.90f : 1.0f;

    private static Vector2 Px(float x, float y) => new((float)Math.Round(x), (float)Math.Round(y));

    private const int TextCacheLimit = 512;
    private static readonly Dictionary<(string Text, int Width, SpriteFont Font), string> _truncateCache = new();
    private static readonly Dictionary<(string Text, int MaxLines), string> _clipLinesCache = new();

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

        if (_truncateCache.Count >= TextCacheLimit)
            _truncateCache.Clear();
        _truncateCache[key] = result;
        return result;
    }

    private static void DrawFittedText(SpriteBatch b, string text, SpriteFont font, Vector2 pos, float maxWidth, Color color, float minScale = 1.0f, float maxScale = 1.0f)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f) return;
        float floor = CrispFloor;
        maxScale = Math.Max(floor, Math.Min(1.0f, maxScale));
        minScale = Math.Clamp(minScale, floor, maxScale);
        Vector2 at = Px(pos.X, pos.Y);
        float rawW = font.MeasureString(text).X;
        if (rawW * maxScale <= maxWidth)
        {
            GrownChildUiText.Draw(b, text, font, at, color, maxScale);
            return;
        }
        float scale = Math.Clamp(maxWidth / rawW, minScale, maxScale);
        string fitted = rawW * scale > maxWidth ? TruncateToWidth(text, font, maxWidth / scale) : text;
        GrownChildUiText.Draw(b, fitted, font, at, color, scale);
        NoteIfCut(text, fitted, at, maxWidth, font.LineSpacing * scale);
    }

    // Text shortened with "..." that the cursor is resting on in the frame being drawn: its full version is the tooltip
    private static Point _cursorThisFrame;
    private static string? _cutTextUnderCursor;
    private static string _cutTipSource = string.Empty;
    private static string _cutTipWrapped = string.Empty;

    private static void NoteIfCut(string? full, string? shown, Vector2 at, float w, float h)
    {
        if (string.IsNullOrEmpty(full) || ReferenceEquals(full, shown) || string.Equals(full, shown, StringComparison.Ordinal))
            return;
        if (_cursorThisFrame.X >= at.X && _cursorThisFrame.X < at.X + w && _cursorThisFrame.Y >= at.Y && _cursorThisFrame.Y < at.Y + h)
            _cutTextUnderCursor = full;
    }

    /// <summary>Full version of the shortened text under the cursor, wrapped once and kept while it stays there.</summary>
    private static string? ResolveCutTextTooltip()
    {
        if (string.IsNullOrEmpty(_cutTextUnderCursor))
            return null;
        if (!string.Equals(_cutTipSource, _cutTextUnderCursor, StringComparison.Ordinal))
        {
            _cutTipSource = _cutTextUnderCursor;
            int wrapW = Math.Clamp(Game1.uiViewport.Width / 2, 240, 560);
            _cutTipWrapped = Game1.parseText(_cutTextUnderCursor.Replace("\r", string.Empty).Replace('\n', ' '), Game1.smallFont, wrapW);
        }
        return _cutTipWrapped;
    }

    private static void DrawCenteredFittedText(SpriteBatch b, string text, SpriteFont font, int centerX, int y, float maxWidth, Color color, float minScale = 1.0f)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f) return;
        float floor = CrispFloor;
        minScale = Math.Clamp(minScale, floor, 1.0f);
        float rawW = font.MeasureString(text).X;
        float scale = rawW > maxWidth ? Math.Clamp(maxWidth / rawW, minScale, 1.0f) : 1.0f;
        string fitted = rawW * scale > maxWidth ? TruncateToWidth(text, font, maxWidth / scale) : text;
        float finalW = font.MeasureString(fitted).X * scale;
        GrownChildUiText.Draw(b, fitted, font, Px(centerX - finalW / 2f, y), color, scale);
        NoteIfCut(text, fitted, new Vector2(centerX - maxWidth / 2f, y), maxWidth, font.LineSpacing * scale);
    }

    private static void DrawTruncatedText(SpriteBatch b, string text, SpriteFont font, Vector2 pos, float maxWidth, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        string fitted = TruncateToWidth(text, font, maxWidth);
        GrownChildUiText.Draw(b, fitted, font, Px(pos.X, pos.Y), color, 1.0f);
        NoteIfCut(text, fitted, pos, maxWidth, font.LineSpacing);
    }

    private static void DrawWrappedClipped(SpriteBatch b, string wrappedText, SpriteFont font, Vector2 pos, int maxHeight, Color color, float minScale = 1.0f)
    {
        if (string.IsNullOrEmpty(wrappedText) || maxHeight <= 16) return;
        float floor = CrispFloor;
        minScale = Math.Clamp(minScale, floor, 1.0f);
        Vector2 sz = font.MeasureString(wrappedText);
        float scale = sz.Y > maxHeight ? Math.Clamp(maxHeight / sz.Y, minScale, 1.0f) : 1.0f;
        string toDraw = wrappedText;
        if (sz.Y * scale > maxHeight)
        {
            float lineH = Math.Max(14f, font.LineSpacing * scale);
            int maxLines = Math.Max(1, (int)Math.Floor(maxHeight / lineH));
            toDraw = ClipToMaxLines(wrappedText, maxLines);
        }
        GrownChildUiText.Draw(b, toDraw, font, Px(pos.X, pos.Y), color, scale);
        NoteIfCut(wrappedText, toDraw, pos, sz.X, maxHeight);
    }

    /// <summary>Keeps the first <paramref name="maxLines"/> pre-wrapped lines and ends the last one with "..." (cached).</summary>
    private static string ClipToMaxLines(string wrappedText, int maxLines)
    {
        var key = (wrappedText, maxLines);
        if (_clipLinesCache.TryGetValue(key, out string? cached))
            return cached;

        string result = wrappedText;
        string[] lines = wrappedText.Replace("\r", string.Empty).Split('\n');
        if (lines.Length > maxLines)
        {
            var kept = lines.Take(maxLines).ToArray();
            string last = kept[maxLines - 1].TrimEnd();
            kept[maxLines - 1] = last.Length > 3 ? last.Substring(0, last.Length - 3).TrimEnd() + "..." : last + "...";
            result = string.Join("\n", kept);
        }

        if (_clipLinesCache.Count >= TextCacheLimit)
            _clipLinesCache.Clear();
        _clipLinesCache[key] = result;
        return result;
    }

    /// <summary>v9.0.0 Draws one 1.0-scale text row if it fully fits above <paramref name="bottom"/>, then advances <paramref name="y"/>.</summary>
    private static void DrawMetaRow(SpriteBatch b, string text, int x, ref int y, float maxW, Color color, int step, int bottom)
    {
        if (string.IsNullOrEmpty(text) || y + Game1.smallFont.LineSpacing > bottom)
            return;
        DrawFittedText(b, text, Game1.smallFont, new Vector2(x, y), maxW, color);
        y += step;
    }

    /// <summary>Like <see cref="DrawMetaRow"/>, but an "A | B | C" row folds at its bars when it is too long and there is room below.</summary>
    private static void DrawFoldingRow(SpriteBatch b, string text, int x, ref int y, float maxW, Color color, int step, int bottom)
    {
        string folded = FoldAtBars(text, maxW);
        int lineH = Game1.smallFont.LineSpacing;
        int extraH = lineH * (CountLines(folded) - 1);
        if (extraH <= 0 || y + lineH + extraH > bottom)
        {
            DrawMetaRow(b, text, x, ref y, maxW, color, step, bottom);
            return;
        }
        GrownChildUiText.Draw(b, folded, Game1.smallFont, Px(x, y), color, 1.0f);
        y += step + extraH;
    }

    private static void DrawScrollArrow(SpriteBatch b, Rectangle rect, Rectangle src, int mx, int my)
    {
        float scale = rect.Contains(mx, my) ? 3.2f : 2.9f;
        float dw = src.Width * scale;
        float dh = src.Height * scale;
        b.Draw(Game1.mouseCursors,
            new Vector2(rect.X + (rect.Width - dw) / 2f, rect.Y + (rect.Height - dh) / 2f),
            src, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.9f);
    }

    private static void DrawTabButton(SpriteBatch b, Rectangle rect, string label, bool active, int mx, int my)
    {
        if (rect == Rectangle.Empty) return;
        bool hovered = rect.Contains(mx, my);
        Color tint = active
            ? new Color(255, 236, 168)
            : (hovered ? new Color(250, 240, 214) : new Color(232, 216, 186));
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, tint, 1f, drawShadow: false);
        DrawCenteredFittedText(b, label, Game1.smallFont, rect.Center.X, rect.Y + (rect.Height - Game1.smallFont.LineSpacing) / 2 + 1, rect.Width - 20f, active ? new Color(72, 34, 14) : Game1.textColor);
    }

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool bold, int mx, int my)
    {
        bool hovered = rect.Contains(mx, my);
        Color boxTint = hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint;
        if (rect.Height >= 42)
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);
        else // low screens: the game's thin frame, so the letters do not step on it
            drawTextureBox(b, Game1.mouseCursors, new Rectangle(403, 373, 9, 9), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 2f, drawShadow: false);
        if (string.IsNullOrEmpty(label))
            return;
        // QA Fix B: smallFont at a crisp 1.0f (truncated with "..." when too long); the fitted text and its size are
        // cached per (label, width), so draw() does no MeasureString / TruncateToWidth / string allocation per frame.
        int maxW = Math.Max(24, rect.Width - 20);
        if (!s_nativeButtonFitCache.TryGetValue((label, maxW), out var fit))
        {
            if (s_nativeButtonFitCache.Count > 256)
                s_nativeButtonFitCache.Clear();
            string fitted = Game1.smallFont.MeasureString(label).X > maxW ? TruncateToWidth(label, Game1.smallFont, maxW) : label;
            fit = (fitted, Game1.smallFont.MeasureString(fitted));
            s_nativeButtonFitCache[(label, maxW)] = fit;
        }
        Vector2 pos = Px(rect.X + (rect.Width - fit.Size.X) / 2f, rect.Y + (rect.Height - fit.Size.Y) / 2f + 1f);
        GrownChildUiText.DrawSmall(b, fit.Text, pos, bold ? new Color(72, 34, 14) : Game1.textColor, 1.0f);
        NoteIfCut(label, fit.Text, new Vector2(rect.X, rect.Y), rect.Width, rect.Height);
    }

    private static readonly Dictionary<(string Label, int MaxW), (string Text, Vector2 Size)> s_nativeButtonFitCache = new();

    internal static void ClearStaticTextCaches()
    {
        _truncateCache.Clear();
        _clipLinesCache.Clear();
        _foldCache.Clear();
        s_nativeButtonFitCache.Clear();
        _cutTextUnderCursor = null;
        _cutTipSource = string.Empty;
        _cutTipWrapped = string.Empty;
    }
}
