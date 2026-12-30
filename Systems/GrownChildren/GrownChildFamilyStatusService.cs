using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Menus;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed class FamilyScheduleBlock
{
    public string TimeLabel { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public string ActivityText { get; set; } = string.Empty;
    public bool IsCurrent { get; set; }
}

public sealed class FamilyChildSnapshot
{
    public bool IsGrown { get; set; }
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string StageSubtitle { get; set; } = string.Empty;

    // Vanilla Child fields
    public Child? VanillaChild { get; set; }
    public int VanillaAge { get; set; }
    public int DaysOld { get; set; }
    public int ToddlerDays { get; set; }
    public int RequiredToddlerDays { get; set; }
    public int DaysUntilAgeTarget { get; set; }
    public int StaggerDaysRemaining { get; set; }
    public int DaysUntilGrowth { get; set; }
    public bool IsDeferredToday { get; set; }
    public string VanillaStageName { get; set; } = string.Empty;
    public string VanillaProgressText { get; set; } = string.Empty;
    public string VanillaTipText { get; set; } = string.Empty;

    // Grown Child fields
    public GrownChildProfile? Profile { get; set; }
    public NPC? LiveNpc { get; set; }
    public string LocationDisplay { get; set; } = string.Empty;
    public Point TileCoords { get; set; }
    public string LiveActivityText { get; set; } = string.Empty;
    public string LiveRouteText { get; set; } = string.Empty;
    public bool IsWaitingAtClosedDoor { get; set; }
    public int FriendshipHearts { get; set; }
    public string BirthdayText { get; set; } = string.Empty;
    public string CareerDisplay { get; set; } = string.Empty;
    public string PersonalityDisplay { get; set; } = string.Empty;
    public string CaveStyleDisplay { get; set; } = string.Empty;
    public string RomanceDisplay { get; set; } = string.Empty;
    public string HomeSummaryText { get; set; } = string.Empty;
    public string WorkSummaryText { get; set; } = string.Empty;
    public string DecorSummaryText { get; set; } = string.Empty;

    // v8.4.0 QoL Live Production, Backpack, Radar & Next Build Forecast (computed ONLY on snapshot refresh, 0 GC in Draw)
    public int CropsPlanted { get; set; }
    public int CropsReady { get; set; }
    public int MachinesWorking { get; set; }
    public int MachinesReady { get; set; }
    public string FishPondSpeciesLabel { get; set; } = string.Empty;
    public int FishPondOccupants { get; set; }
    public int FishPondMaxOccupants { get; set; }
    public bool FishPondHasOutput { get; set; }
    public int ForestryTodayCount { get; set; }
    public int WoodInBagCount { get; set; }
    public int StoneInBagCount { get; set; }
    public int FiberInBagCount { get; set; }
    public int HarvestInBasketCount { get; set; }
    public int ExtraBackpackItemsCount { get; set; }
    public int SeedsInBagTotal { get; set; }
    public int FishInBasketCount { get; set; }
    public int ForageInBasketCount { get; set; }
    public string FishingRodTierLabel { get; set; } = string.Empty;
    public string BackpackOverviewLine { get; set; } = string.Empty;
    public string BackpackEmpireLine { get; set; } = string.Empty;
    public string LiveRouteSummary { get; set; } = string.Empty;
    public EstateNextBuildForecast NextBuildForecast { get; set; } = new();

    // Shared smart guidance & schedule
    public string NextStepGuidance { get; set; } = string.Empty;
    public List<FamilyScheduleBlock> TodaySchedule { get; set; } = new();
}

/// <summary>
/// v8.9.8 Single read-only source of truth for the Family QoL Hub:
/// - Unified snapshots for BOTH vanilla children (newborn/baby/crawler/toddler with exact growth countdown)
///   and promoted grown children (live radar, route, smart "What's Next?" assistant, and today's schedule).
/// - Discreet HUD Family button below the clock/gold box (60-tick cached child check, 0 FPS impact, PC + Android).
/// - Smart morning digest that fires ONLY on days with a notable milestone/alert.
/// - 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D, 0 save mutations, 100% Co-op safe.
/// </summary>
public sealed class GrownChildFamilyStatusService
{
    public static GrownChildFamilyStatusService Instance { get; } = new();

    private const ulong ChildCacheIntervalTicks = 60UL;
    private const ulong DigestDelayTicks = 110UL;

    // v9.3.5 Per-screen mutable UI, morning-digest, layout cache, and gamepad snap state (Split-Screen safe)
    private sealed class ScreenHudState
    {
        public bool CachedHasAnyChild;
        public ulong CachedHasAnyChildTick;
        public long CachedOwnerId;

        public Rectangle HudBtnRect = Rectangle.Empty;
        public bool HudBtnDrawnThisFrame;
        public string CachedHudLang = string.Empty;
        public string? CachedHudLabel;
        public Vector2 CachedHudTextSize;

        public IClickableMenu? LayoutMenu;
        public Rectangle LayoutMenuBounds;
        public int LayoutTab = -1;
        public int LayoutVw;
        public int LayoutVh;
        public string LayoutLang = string.Empty;
        public Rectangle LayoutRect = Rectangle.Empty;
        public bool LayoutCompact;
        public string LayoutReason = "NotComputed";
        public readonly List<Rectangle> LayoutBlockers = new(64);

        public bool MorningDigestPending;
        public ulong MorningDigestEarliestTick;
        public bool MorningDigestShownToday;

        public readonly ClickableComponent FamilySnapComponent = new(Rectangle.Empty, FamilyHubSnapComponentName)
        {
            myID = FamilyHubSnapComponentId,
            leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            rightNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            downNeighborID = ClickableComponent.SNAP_AUTOMATIC
        };
        public InventoryPage? SnapHostPage;
    }

    private readonly PerScreen<ScreenHudState> _screen = new(() => new ScreenHudState());

    private bool _cachedHasAnyChild { get => _screen.Value.CachedHasAnyChild; set => _screen.Value.CachedHasAnyChild = value; }
    private ulong _cachedHasAnyChildTick { get => _screen.Value.CachedHasAnyChildTick; set => _screen.Value.CachedHasAnyChildTick = value; }
    private long _cachedOwnerId { get => _screen.Value.CachedOwnerId; set => _screen.Value.CachedOwnerId = value; }

    // v8.4.0 Family button lives in the GameMenu inventory tab (no HUD clutter under the clock)
    private bool _hudBtnDrawnThisFrame { get => _screen.Value.HudBtnDrawnThisFrame; set => _screen.Value.HudBtnDrawnThisFrame = value; }
    private string _cachedHudLang { get => _screen.Value.CachedHudLang; set => _screen.Value.CachedHudLang = value; }
    private string? _cachedHudLabel { get => _screen.Value.CachedHudLabel; set => _screen.Value.CachedHudLabel = value; }
    private Vector2 _cachedHudTextSize { get => _screen.Value.CachedHudTextSize; set => _screen.Value.CachedHudTextSize = value; }

    // Layout cache: recomputed only when the GameMenu instance / bounds / tab / uiViewport / language change
    private IClickableMenu? _layoutMenu { get => _screen.Value.LayoutMenu; set => _screen.Value.LayoutMenu = value; }
    private Rectangle _layoutMenuBounds { get => _screen.Value.LayoutMenuBounds; set => _screen.Value.LayoutMenuBounds = value; }
    private int _layoutTab { get => _screen.Value.LayoutTab; set => _screen.Value.LayoutTab = value; }
    private int _layoutVw { get => _screen.Value.LayoutVw; set => _screen.Value.LayoutVw = value; }
    private int _layoutVh { get => _screen.Value.LayoutVh; set => _screen.Value.LayoutVh = value; }
    private string _layoutLang { get => _screen.Value.LayoutLang; set => _screen.Value.LayoutLang = value; }
    private Rectangle _layoutRect { get => _screen.Value.LayoutRect; set => _screen.Value.LayoutRect = value; }
    private bool _layoutCompact { get => _screen.Value.LayoutCompact; set => _screen.Value.LayoutCompact = value; }
    private string _layoutReason { get => _screen.Value.LayoutReason; set => _screen.Value.LayoutReason = value; }
    private List<Rectangle> _layoutBlockers => _screen.Value.LayoutBlockers;

    // Sister project (Valley Buddies: Untold Stories) draws its own icon right under the organize button:
    // detected once at startup so the Family button lands below it and above the trash can.
    private bool _hasUntoldStoriesInventoryIcon;
    private const int UntoldStoriesIconSlotSize = 72;

    /// <summary>
    /// One-time startup detection (never per frame) of the Valley Buddies sister project that adds an inventory icon
    /// under <c>InventoryPage.organizeButton</c>. Matches any loaded UniqueID containing "UntoldStories".
    /// </summary>
    public void DetectCompanionInventoryButtons(IModRegistry? registry)
    {
        _hasUntoldStoriesInventoryIcon = false;
        if (registry == null)
            return;
        foreach (var mod in registry.GetAll())
        {
            string? id = mod?.Manifest?.UniqueID;
            if (!string.IsNullOrEmpty(id) && id.Contains("UntoldStories", StringComparison.OrdinalIgnoreCase))
            {
                _hasUntoldStoriesInventoryIcon = true;
                ModEntry.ModMonitor?.Log($"[GrownChildren][FamilyBtn] Sister inventory icon detected ({id}): Family button reserves the slot under the organize button.", LogLevel.Trace);
                break;
            }
        }
        InvalidateHudLayoutCache();
    }

    private bool _morningDigestPending { get => _screen.Value.MorningDigestPending; set => _screen.Value.MorningDigestPending = value; }
    private ulong _morningDigestEarliestTick { get => _screen.Value.MorningDigestEarliestTick; set => _screen.Value.MorningDigestEarliestTick = value; }
    private bool _morningDigestShownToday { get => _screen.Value.MorningDigestShownToday; set => _screen.Value.MorningDigestShownToday = value; }

    private GrownChildFamilyStatusService() { }

    public void InvalidateChildCache()
    {
        _cachedHasAnyChildTick = 0UL;
    }

    public void InvalidateHudLayoutCache()
    {
        _hudBtnDrawnThisFrame = false;
        _layoutMenu = null;
        _layoutRect = Rectangle.Empty;
        _layoutReason = "NotComputed";
        DetachFamilySnapComponent();
    }

    /// <summary>v9.3.5 Releases cached menu and gamepad snap references immediately when the inventory closes on this screen.</summary>
    public void OnInventoryMenuChanged(IClickableMenu? oldMenu, IClickableMenu? newMenu)
    {
        if (oldMenu is GameMenu && !ReferenceEquals(oldMenu, newMenu))
        {
            InvalidateHudLayoutCache();
        }
        else if (_layoutMenu != null && !ReferenceEquals(newMenu, _layoutMenu))
        {
            _layoutMenu = null;
            if (_snapHostPage != null)
                DetachFamilySnapComponent();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Gamepad snap target: one stable ClickableComponent registered in InventoryPage.allClickableComponents
    // while the Family button is visible (0 Harmony, 0 per-frame allocations, never duplicated).
    // ─────────────────────────────────────────────────────────────────────────

    public const int FamilyHubSnapComponentId = 7900001;
    private const string FamilyHubSnapComponentName = "VB_FamilyHubButton";

    private ClickableComponent _familySnapComponent => _screen.Value.FamilySnapComponent;
    private InventoryPage? _snapHostPage { get => _screen.Value.SnapHostPage; set => _screen.Value.SnapHostPage = value; }

    /// <summary>Inserts (once) or refreshes the snap component bounds inside the inventory page. Linear check, no allocation.</summary>
    private void AttachFamilySnapComponent(InventoryPage page, Rectangle rect)
    {
        if (_snapHostPage != null && !ReferenceEquals(_snapHostPage, page))
            DetachFamilySnapComponent();

        _familySnapComponent.bounds = rect;
        _familySnapComponent.visible = true;
        page.allClickableComponents ??= new List<ClickableComponent>();
        var list = page.allClickableComponents;
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], _familySnapComponent))
            {
                _snapHostPage = page;
                return;
            }
        }
        list.Add(_familySnapComponent);
        _snapHostPage = page;
    }

    /// <summary>Removes the snap component from the page it was inserted into (if still present).</summary>
    private void DetachFamilySnapComponent()
    {
        var page = _snapHostPage;
        _snapHostPage = null;
        _familySnapComponent.visible = false;
        if (page == null)
            return;
        page.allClickableComponents?.Remove(_familySnapComponent);
        if (ReferenceEquals(page.currentlySnappedComponent, _familySnapComponent))
            page.currentlySnappedComponent = null;
    }

    private bool IsFamilySnapComponentSnapped()
    {
        if (Game1.options == null || !Game1.options.gamepadControls || !Game1.options.snappyMenus)
            return false;
        return _snapHostPage != null
            && _familySnapComponent.visible
            && _snapHostPage.currentlySnappedComponent?.myID == FamilyHubSnapComponentId;
    }

    public void OnDayStarted()
    {
        InvalidateChildCache();
        _morningDigestShownToday = false;
        _morningDigestPending = false;
        _morningDigestEarliestTick = 0UL;

        if (!Context.IsWorldReady || Game1.player == null)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;
        if (ModEntry.Config?.EnableChildMorningDigest == false)
            return;

        _morningDigestPending = true;
        _morningDigestEarliestTick = ModEntry.CurrentTick + DigestDelayTicks;
    }

    public void OnReturnedToTitle()
    {
        InvalidateChildCache();
        _cachedHasAnyChild = false;
        _cachedOwnerId = 0L;
        _cachedHudLabel = null;
        InvalidateHudLayoutCache();
        _morningDigestPending = false;
        _morningDigestShownToday = false;
        _morningDigestEarliestTick = 0UL;
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            _morningDigestPending = false;
            _hudBtnDrawnThisFrame = false;
            return;
        }
        if (!cfg.EnableChildMorningDigest)
        {
            _morningDigestPending = false;
        }
        if (!cfg.ShowFamilyHudButton)
        {
            _hudBtnDrawnThisFrame = false;
        }
    }

    public void Update(ulong gameTick)
    {
        if (!_morningDigestPending || _morningDigestShownToday || !Context.IsWorldReady || Game1.player == null)
            return;
        if (gameTick < _morningDigestEarliestTick)
            return;
        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
            || Game1.fadeToBlack || Game1.globalFade || Game1.paused)
            return;

        _morningDigestPending = false;
        if (!GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableChildMorningDigest == false)
            return;

        string? digestMsg = BuildMorningDigestIfNotable(Game1.player);
        if (!string.IsNullOrWhiteSpace(digestMsg))
        {
            _morningDigestShownToday = true;
            Game1.addHUDMessage(new HudNotice(digestMsg, HUDMessage.newQuest_type));
        }
    }

    public bool HasAnyChildForOwner(Farmer? owner)
    {
        if (!Context.IsWorldReady || owner == null)
            return false;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return false;

        ulong now = ModEntry.CurrentTick;
        if (_cachedHasAnyChildTick > 0UL
            && _cachedOwnerId == owner.UniqueMultiplayerID
            && now >= _cachedHasAnyChildTick
            && (now - _cachedHasAnyChildTick) < ChildCacheIntervalTicks)
        {
            return _cachedHasAnyChild;
        }

        _cachedOwnerId = owner.UniqueMultiplayerID;
        _cachedHasAnyChildTick = now;

        var reg = GrownChildRegistryService.Instance;
        bool hasGrown = reg.GetAllProfiles().Any(p =>
            p != null && (p.OwnerFarmerId == owner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)));
        if (hasGrown)
        {
            _cachedHasAnyChild = true;
            return true;
        }

        var home = Utility.getHomeOfFarmer(owner);
        bool hasVanilla = home?.characters != null
            && home.characters.OfType<Child>().Any(c => c != null && !c.IsInvisible);
        _cachedHasAnyChild = hasVanilla;
        return hasVanilla;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.4.0 Family Button inside the GameMenu inventory tab (PC mouse, gamepad cursor, Android touch).
    // Drawn from Display.RenderedActiveMenu, clicked from Input.ButtonPressed: 0 Harmony patches.
    // ─────────────────────────────────────────────────────────────────────────

    private const float MenuBtnTextScale = 0.86f;
    private const int MenuBtnHeight = 48;
    private const int MenuBtnCompactSize = 56;
    private const int MenuBtnGap = 8;

    public static Point GetCanonicalUiMousePosition()
    {
        float uiScale = Game1.options != null && Game1.options.uiScale > 0.1f ? Game1.options.uiScale : 1f;
        var ms = Game1.input.GetMouseState();
        return new Point((int)Math.Round(ms.X / uiScale), (int)Math.Round(ms.Y / uiScale));
    }

    public string GetFamilyHudDebugReport()
    {
        bool eligible = IsFamilyMenuButtonEligible(out GameMenu? gm, out string blockReason);
        bool computed = eligible && gm != null && TryGetFamilyMenuButtonRect(gm, out _, out _);
        Point uiMouse = GetCanonicalUiMousePosition();
        float uiScale = Game1.options?.uiScale ?? 1f;
        float zoom = Game1.options?.zoomLevel ?? 1f;
        string activeMenu = Game1.activeClickableMenu?.GetType().Name ?? "null";
        string tab = Game1.activeClickableMenu is GameMenu g ? g.currentTab.ToString() : "-";
        Rectangle gmBounds = gm != null ? new Rectangle(gm.xPositionOnScreen, gm.yPositionOnScreen, gm.width, gm.height) : Rectangle.Empty;

        return string.Join(Environment.NewLine, new[]
        {
            $"[Family Btn Debug] Placement=GameMenu inventory tab | Eligible={eligible} (Reason={blockReason}) | HasChild={HasAnyChildForOwner(Game1.player)} | ShowBtn={ModEntry.Config?.ShowFamilyHudButton}",
            $"[Family Btn Debug] Rect={(computed ? _layoutRect : Rectangle.Empty)} | Compact={_layoutCompact} | Layout={_layoutReason} | Drawn={_hudBtnDrawnThisFrame} | Blockers={_layoutBlockers.Count} | GameMenu={gmBounds} | tab={tab}",
            $"[Family Btn Debug] MouseUI=({uiMouse.X},{uiMouse.Y}) | GetMouseTrue=({Game1.getMouseX(ui_scale: true)},{Game1.getMouseY(ui_scale: true)}) | uiViewport={Game1.uiViewport.Width}x{Game1.uiViewport.Height} | uiScale={uiScale:0.##} | zoomLevel={zoom:0.##} | activeMenu={activeMenu} | heldItem={Game1.player?.CursorSlotItem != null}"
        });
    }

    private bool IsFamilyMenuButtonEligible(out GameMenu? gm, out string blockReason)
    {
        gm = null;
        blockReason = "OK";
        if (!Context.IsWorldReady || Game1.player == null) { blockReason = "WorldNotReady"; return false; }
        if (Game1.activeClickableMenu is not GameMenu menu) { blockReason = $"activeMenu={Game1.activeClickableMenu?.GetType().Name ?? "null"}"; return false; }
        if (menu.currentTab != GameMenu.inventoryTab) { blockReason = $"tab={menu.currentTab}"; return false; }
        if (menu.GetChildMenu() != null) { blockReason = "childMenuOpen"; return false; }
        if (menu.GetCurrentPage() is not InventoryPage) { blockReason = "pageNotInventory"; return false; }
        if (Game1.game1.takingMapScreenshot) { blockReason = "takingMapScreenshot"; return false; }
        if (ModEntry.Config?.EnableMod == false) { blockReason = "EnableMod=false"; return false; }
        if (ModEntry.Config?.EnableGrownChildren == false) { blockReason = "EnableGrownChildren=false"; return false; }
        if (ModEntry.Config?.ShowFamilyHudButton == false) { blockReason = "ShowFamilyHudButton=false"; return false; }
        if (!GrownChildRegistryService.Instance.IsSystemActive) { blockReason = "SystemInactive"; return false; }
        if (!HasAnyChildForOwner(Game1.player)) { blockReason = "NoChildForOwner"; return false; }
        gm = menu;
        return true;
    }

    /// <summary>
    /// Returns the cached button rect for <paramref name="gm"/>; recomputes the layout only when the GameMenu
    /// instance, its bounds, tab, uiViewport size or language changed (0 allocations on cache hits).
    /// </summary>
    private bool TryGetFamilyMenuButtonRect(GameMenu gm, out Rectangle rect, out bool compact)
    {
        string curLang = I18n.GetActiveLanguageCode();
        if (_cachedHudLabel == null || !string.Equals(_cachedHudLang, curLang, StringComparison.Ordinal))
        {
            _cachedHudLang = curLang;
            _cachedHudLabel = I18n.Get("grown_child.family_hub.hud_btn");
            _cachedHudTextSize = Game1.smallFont.MeasureString(_cachedHudLabel);
        }

        Rectangle gmBounds = new(gm.xPositionOnScreen, gm.yPositionOnScreen, gm.width, gm.height);
        int vw = Game1.uiViewport.Width;
        int vh = Game1.uiViewport.Height;
        bool cacheHit = ReferenceEquals(_layoutMenu, gm)
            && _layoutMenuBounds == gmBounds
            && _layoutTab == gm.currentTab
            && _layoutVw == vw
            && _layoutVh == vh
            && string.Equals(_layoutLang, curLang, StringComparison.Ordinal);

        if (!cacheHit)
        {
            _layoutMenu = gm;
            _layoutMenuBounds = gmBounds;
            _layoutTab = gm.currentTab;
            _layoutVw = vw;
            _layoutVh = vh;
            _layoutLang = curLang;
            ComputeFamilyMenuButtonLayout(gm, gmBounds, vw, vh);
        }

        rect = _layoutRect;
        compact = _layoutCompact;

        // Keep the gamepad snap target in sync with the visible button (re-inserted if the page rebuilt its list)
        if (rect != Rectangle.Empty && gm.GetCurrentPage() is InventoryPage invPage)
            AttachFamilySnapComponent(invPage, rect);
        else
            DetachFamilySnapComponent();

        return rect != Rectangle.Empty;
    }

    private void ComputeFamilyMenuButtonLayout(GameMenu gm, Rectangle gmBounds, int vw, int vh)
    {
        _layoutRect = Rectangle.Empty;
        _layoutCompact = false;
        _layoutReason = "NoSafeSlot";

        // Collect every interactive rect of the GameMenu + inventory page (tabs, close, organize, trash,
        // Junimo note, equipment, slots, any modded component). Runs only on layout cache misses.
        _layoutBlockers.Clear();
        int rightScanStartY = gmBounds.Y + 96;
        AddBlocker(gm.upperRightCloseButton);
        if (gm.tabs != null)
            for (int i = 0; i < gm.tabs.Count; i++) AddBlocker(gm.tabs[i]);
        if (gm.allClickableComponents != null)
            for (int i = 0; i < gm.allClickableComponents.Count; i++) AddBlocker(gm.allClickableComponents[i]);
        if (gm.GetCurrentPage() is InventoryPage page)
        {
            AddBlocker(page.organizeButton);
            // Synthetic blocker for the sister project's icon drawn just below the organize button, so the
            // right-column scan places the Family button under it and above the trash can (same rect for draw + click)
            if (_hasUntoldStoriesInventoryIcon && page.organizeButton != null)
            {
                Rectangle org = page.organizeButton.bounds;
                Rectangle sisterIcon = new(org.X, org.Bottom + 8, UntoldStoriesIconSlotSize, UntoldStoriesIconSlotSize);
                _layoutBlockers.Add(sisterIcon);
                rightScanStartY = sisterIcon.Bottom + 4;
            }
            AddBlocker(page.trashCan);
            AddBlocker(page.junimoNoteIcon);
            AddBlocker(page.upperRightCloseButton);
            if (page.equipmentIcons != null)
                for (int i = 0; i < page.equipmentIcons.Count; i++) AddBlocker(page.equipmentIcons[i]);
            if (page.inventory?.inventory != null)
                for (int i = 0; i < page.inventory.inventory.Count; i++) AddBlocker(page.inventory.inventory[i]);
            if (page.allClickableComponents != null)
                for (int i = 0; i < page.allClickableComponents.Count; i++) AddBlocker(page.allClickableComponents[i]);
        }

        int fullW = Math.Clamp((int)Math.Ceiling(_cachedHudTextSize.X * MenuBtnTextScale) + 44, 120, 240);
        int rightX = gmBounds.Right + MenuBtnGap + 4;
        int leftXFull = gmBounds.X - fullW - MenuBtnGap;
        int leftXCompact = gmBounds.X - MenuBtnCompactSize - MenuBtnGap;

        // 1. Right of the GameMenu, full label, scanning between organize / Junimo note / trash
        if (TryScanColumn(rightX, fullW, MenuBtnHeight, rightScanStartY, gmBounds, vw, vh, out _screen.Value.LayoutRect)) { _layoutReason = rightScanStartY > gmBounds.Y + 96 ? "RightFullUnderSisterIcon" : "RightFull"; return; }
        // 2. Right of the GameMenu, compact heart (narrow screens / Android)
        if (TryScanColumn(rightX, MenuBtnCompactSize, MenuBtnCompactSize, rightScanStartY, gmBounds, vw, vh, out _screen.Value.LayoutRect)) { _layoutCompact = true; _layoutReason = "RightCompact"; return; }
        // 3. Above the GameMenu top-right edge, left of the close button and right of the tabs
        int aboveY = gmBounds.Y - MenuBtnCompactSize - MenuBtnGap;
        for (int x = gmBounds.Right - MenuBtnCompactSize - 64; x >= gmBounds.X + gmBounds.Width / 2; x -= 8)
        {
            Rectangle cand = new(x, aboveY, MenuBtnCompactSize, MenuBtnCompactSize);
            if (IsMenuButtonSlotFree(cand, vw, vh)) { _layoutRect = cand; _layoutCompact = true; _layoutReason = "AboveCompact"; return; }
        }
        // 4. Left of the GameMenu (full, then compact)
        if (TryScanColumn(leftXFull, fullW, MenuBtnHeight, gmBounds.Y + 96, gmBounds, vw, vh, out _screen.Value.LayoutRect)) { _layoutReason = "LeftFull"; return; }
        if (TryScanColumn(leftXCompact, MenuBtnCompactSize, MenuBtnCompactSize, gmBounds.Y + 96, gmBounds, vw, vh, out _screen.Value.LayoutRect)) { _layoutCompact = true; _layoutReason = "LeftCompact"; return; }

        _layoutRect = Rectangle.Empty;
    }

    private void AddBlocker(ClickableComponent? c)
    {
        if (c == null || !c.visible || c.bounds.Width <= 0 || c.bounds.Height <= 0)
            return;
        // Our own snap target never blocks the Family button slot it mirrors
        if (ReferenceEquals(c, _familySnapComponent) || c.myID == FamilyHubSnapComponentId)
            return;
        _layoutBlockers.Add(c.bounds);
    }

    private bool TryScanColumn(int x, int w, int h, int yStart, Rectangle gmBounds, int vw, int vh, out Rectangle found)
    {
        found = Rectangle.Empty;
        int yEnd = gmBounds.Bottom - h - 16;
        for (int y = yStart; y <= yEnd; y += 8)
        {
            Rectangle cand = new(x, y, w, h);
            if (IsMenuButtonSlotFree(cand, vw, vh))
            {
                found = cand;
                return true;
            }
        }
        return false;
    }

    private bool IsMenuButtonSlotFree(Rectangle cand, int vw, int vh)
    {
        // Clamp inside Game1.uiViewport with an 8 px safe margin (notched Android screens)
        if (cand.X < 8 || cand.Y < 8 || cand.Right > vw - 8 || cand.Bottom > vh - 8)
            return false;
        Rectangle padded = new(cand.X - 6, cand.Y - 6, cand.Width + 12, cand.Height + 12);
        for (int i = 0; i < _layoutBlockers.Count; i++)
        {
            if (_layoutBlockers[i].Intersects(padded))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Draws the Family button next to the GameMenu inventory tab. Called from <c>Display.RenderedActiveMenu</c>
    /// (UI coordinates, after the menu). 0 allocations per frame: cached label/size/layout, struct-only math.
    /// </summary>
    public void DrawFamilyMenuButton(SpriteBatch b)
    {
        _hudBtnDrawnThisFrame = false;

        if (!IsFamilyMenuButtonEligible(out GameMenu? gm, out _) || gm == null)
        {
            // Release the GameMenu reference as soon as it is gone (no stale menu kept alive)
            if (_layoutMenu != null && !ReferenceEquals(Game1.activeClickableMenu, _layoutMenu))
                _layoutMenu = null;
            // Button hidden (other tab, child menu, closed menu...): retire the gamepad snap target
            if (_snapHostPage != null)
                DetachFamilySnapComponent();
            return;
        }
        if (!TryGetFamilyMenuButtonRect(gm, out Rectangle rect, out bool compact) || _cachedHudLabel == null)
            return;

        _hudBtnDrawnThisFrame = true;

        int mx = Game1.getMouseX(ui_scale: true);
        int my = Game1.getMouseY(ui_scale: true);
        bool hovered = rect.Contains(mx, my);

        Color tint = hovered ? new Color(255, 248, 224) : new Color(246, 232, 200);
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            rect.X, rect.Y, rect.Width, rect.Height, tint, 1f, drawShadow: true);

        // Native heart icon from mouseCursors (211, 428, 7, 6)
        Rectangle heartSrc = new(211, 428, 7, 6);
        if (compact)
        {
            float hs = hovered ? 4.4f : 4f;
            Vector2 heartPos = new(rect.Center.X - 7f * hs / 2f, rect.Center.Y - 6f * hs / 2f);
            b.Draw(Game1.mouseCursors, heartPos, heartSrc, Color.White, 0f, Vector2.Zero, hs, SpriteEffects.None, 0.9f);
        }
        else
        {
            Vector2 textSz = _cachedHudTextSize;
            const int iconW = 14;
            float contentW = iconW + 8f + textSz.X * MenuBtnTextScale;
            float startX = rect.X + (rect.Width - contentW) / 2f;
            b.Draw(Game1.mouseCursors, new Vector2(startX, rect.Y + (rect.Height - 12) / 2f), heartSrc, Color.White, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0.9f);
            GrownChildUiText.Draw(b, _cachedHudLabel, Game1.smallFont,
                new Vector2(startX + iconW + 8f, rect.Y + (rect.Height - textSz.Y * MenuBtnTextScale) / 2f + 1f),
                hovered ? new Color(78, 36, 14) : Game1.textColor, MenuBtnTextScale);
        }

        if (hovered)
        {
            if (compact)
                IClickableMenu.drawHoverText(b, _cachedHudLabel, Game1.smallFont);
            // Our button is drawn after the GameMenu: redraw the cursor (and any held item) on top of it
            gm.drawMouse(b);
        }
    }

    /// <summary>
    /// Handles a click / tap / gamepad A on the GameMenu Family button. Returns true when the input was consumed
    /// (ModEntry then calls <c>Helper.Input.Suppress</c> so the inventory never receives it).
    /// </summary>
    public bool TryHandleFamilyMenuButtonClick(int uiX, int uiY)
    {
        if (!IsFamilyMenuButtonEligible(out GameMenu? gm, out string blockReason) || gm == null)
            return false;
        if (!TryGetFamilyMenuButtonRect(gm, out Rectangle rect, out _))
            return false;

        Point canonicalUi = GetCanonicalUiMousePosition();
        bool snappedOnButton = IsFamilySnapComponentSnapped();
        if (!snappedOnButton && !rect.Contains(uiX, uiY) && !rect.Contains(canonicalUi.X, canonicalUi.Y))
            return false;

        // Never close the inventory while an item is held on the cursor (it would be dropped / lost)
        if (Game1.player.CursorSlotItem != null)
        {
            Game1.playSound("cancel");
            return true;
        }

        if (Game1.fadeToBlack || Game1.globalFade)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][FamilyBtn] Click ignored during screen fade ({blockReason}).", LogLevel.Trace);
            return true;
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][FamilyBtn] GameMenu Family button clicked at UI({uiX},{uiY}) inside {rect} ({_layoutReason}, uiScale={Game1.options?.uiScale:0.##}, zoom={Game1.options?.zoomLevel:0.##}).",
            LogLevel.Trace);

        Game1.playSound("bigSelect");
        DetachFamilySnapComponent();
        gm.exitThisMenuNoSound();
        _layoutMenu = null;
        // The click is consumed even if the Hub failed to open (the launcher already logged the error)
        GrownChildMenuLauncher.TryRunImmediate(
            "FamilyMenuButton",
            () => Game1.activeClickableMenu = new GrownChildFamilyHubMenu(Game1.player));
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Unified Family Snapshots (Grown Children + Vanilla Babies/Toddlers)
    // ─────────────────────────────────────────────────────────────────────────

    public List<FamilyChildSnapshot> GetFamilySnapshots(Farmer? owner)
    {
        var result = new List<FamilyChildSnapshot>();
        if (!Context.IsWorldReady)
            return result;

        Farmer activeOwner = owner ?? Game1.player;
        if (activeOwner == null)
            return result;

        var reg = GrownChildRegistryService.Instance;
        var ownProfiles = reg.GetAllProfiles()
            .Where(p => p != null && (p.OwnerFarmerId == activeOwner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)))
            .OrderBy(p => p.SlotIndex)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var promotedSourceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in ownProfiles)
        {
            if (!string.IsNullOrWhiteSpace(profile.SourceChildName))
                promotedSourceNames.Add(profile.SourceChildName);
            result.Add(BuildGrownSnapshot(profile, activeOwner));
        }

        // Compute staggered growth wait if another child of this farmer grew naturally less than 28 days ago
        int lastPromotedDay = 0;
        if (ownProfiles.Count > 0)
            lastPromotedDay = ownProfiles.Max(p => p.GrownOnTotalDay);
        int staggerDays = (!GrownChildLiveQaService.Instance.IsActive && lastPromotedDay > 0)
            ? Math.Max(0, 28 - (Game1.Date.TotalDays - lastPromotedDay))
            : 0;

        var home = Utility.getHomeOfFarmer(activeOwner);
        if (home?.characters != null)
        {
            var vanillaKids = home.characters
                .OfType<Child>()
                .Where(c => c != null && !c.IsInvisible && !promotedSourceNames.Contains(c.Name ?? string.Empty))
                .OrderByDescending(c => c.daysOld.Value)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var ch in vanillaKids)
            {
                result.Add(BuildVanillaSnapshot(ch, activeOwner, staggerDays));
            }
        }

        return result;
    }

    private FamilyChildSnapshot BuildVanillaSnapshot(Child child, Farmer owner, int staggerDays)
    {
        string displayName = string.IsNullOrWhiteSpace(child.displayName) ? child.Name : child.displayName;
        int daysOld = Math.Max(0, child.daysOld.Value);
        int age = child.Age;
        int requiredToddlerDays = Math.Clamp(ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56, 1, 112);
        int toddlerDays = age >= 3 ? Math.Max(0, daysOld - 55) : 0;
        int daysUntilAgeTarget = age >= 3
            ? Math.Max(0, (55 + requiredToddlerDays) - daysOld)
            : Math.Max(1, (55 + requiredToddlerDays) - daysOld);
        int daysUntilGrowth = Math.Max(daysUntilAgeTarget, staggerDays);
        bool deferredToday = GrownChildRegistryService.Instance.IsChildDeferredToday(owner.UniqueMultiplayerID, child.Name);

        string stageKey = age switch
        {
            0 => "grown_child.family_hub.vanilla_stage.newborn",
            1 => "grown_child.family_hub.vanilla_stage.baby",
            2 => "grown_child.family_hub.vanilla_stage.crawler",
            _ => "grown_child.family_hub.vanilla_stage.toddler"
        };
        string stageName = I18n.Get(stageKey);
        string subtitle = I18n.Get("grown_child.family_hub.vanilla_card_sub", new
        {
            stage = stageName,
            days = daysOld.ToString()
        });

        string progressText = daysUntilGrowth <= 0
            ? I18n.Get("grown_child.family_hub.vanilla_ready_bar", new
            {
                current = Math.Min(toddlerDays, requiredToddlerDays).ToString(),
                required = requiredToddlerDays.ToString()
            })
            : I18n.Get("grown_child.family_hub.vanilla_countdown_bar", new
            {
                daysLeft = daysUntilGrowth.ToString(),
                current = Math.Min(toddlerDays, requiredToddlerDays).ToString(),
                required = requiredToddlerDays.ToString()
            });

        string guidance;
        if (deferredToday)
        {
            guidance = I18n.Get("grown_child.family_hub.vanilla_guide_deferred", new { childName = displayName });
        }
        else if (daysUntilGrowth <= 0)
        {
            guidance = I18n.Get("grown_child.family_hub.vanilla_guide_ready", new { childName = displayName });
        }
        else if (staggerDays > daysUntilAgeTarget && staggerDays > 0)
        {
            guidance = I18n.Get("grown_child.family_hub.vanilla_guide_stagger", new
            {
                childName = displayName,
                daysLeft = staggerDays.ToString()
            });
        }
        else
        {
            guidance = I18n.Get("grown_child.family_hub.vanilla_guide_growing", new
            {
                childName = displayName,
                stage = stageName,
                daysOld = daysOld.ToString(),
                daysLeft = daysUntilGrowth.ToString()
            });
        }

        return new FamilyChildSnapshot
        {
            IsGrown = false,
            Key = $"vanilla:{child.Name}",
            DisplayName = displayName,
            StageSubtitle = subtitle,
            VanillaChild = child,
            VanillaAge = age,
            DaysOld = daysOld,
            ToddlerDays = toddlerDays,
            RequiredToddlerDays = requiredToddlerDays,
            DaysUntilAgeTarget = daysUntilAgeTarget,
            StaggerDaysRemaining = staggerDays,
            DaysUntilGrowth = daysUntilGrowth,
            IsDeferredToday = deferredToday,
            VanillaStageName = stageName,
            VanillaProgressText = progressText,
            NextStepGuidance = guidance,
            VanillaTipText = I18n.Get("grown_child.family_hub.vanilla_tip")
        };
    }

    private FamilyChildSnapshot BuildGrownSnapshot(GrownChildProfile profile, Farmer owner)
    {
        if (Context.IsMainPlayer)
            GrownChildHomeDecorService.EnsureThemeAssigned(profile, persist: false);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);

        int stage = Math.Clamp(profile.GrowthStage, 1, 4);
        string career = I18n.Get(GrownChildCareerRegistry.Resolve(profile).DisplayNameI18nKey);
        string subtitle = I18n.Get("grown_child.family_hub.grown_card_sub", new
        {
            career,
            stage = stage.ToString()
        });

        string rawLoc = npc?.currentLocation?.NameOrUniqueName ?? profile.HomeLocationName ?? "FarmHouse";
        string locDisplay = LocalizeLocationName(rawLoc, profile);
        Point coords = npc != null ? npc.TilePoint : Point.Zero;

        string liveActivity = ResolveLiveActivityText(profile, npc, out string routeText, out bool waitingDoor);
        string guidance = ResolveNextStepGuidance(profile, owner);
        var schedule = BuildTodayScheduleSummary(profile, owner);

        int hearts = owner.getFriendshipHeartLevelForNPC(profile.ChildNpcId);
        string seasonKey = (profile.BirthdaySeason ?? "spring").ToLowerInvariant() switch
        {
            "summer" => "grown_child.season.summer",
            "fall" => "grown_child.season.fall",
            "winter" => "grown_child.season.winter",
            _ => "grown_child.season.spring"
        };
        string birthdayText = $"{I18n.Get(seasonKey)} {Math.Clamp(profile.BirthdayDay, 1, 28)}";

        string persKey = (profile.PersonalityArchetype ?? "Adventurous").ToLowerInvariant() switch
        {
            "scholarly" => "grown_child.personality.scholarly.name",
            "shy" => "grown_child.personality.shy.name",
            "playful" => "grown_child.personality.playful.name",
            "cozy" or "helpful" => "grown_child.personality.cozy.name",
            _ => "grown_child.personality.adventurous.name"
        };
        string caveKey = (profile.CaveArchetype ?? "MinerArtisan").ToLowerInvariant() switch
        {
            "vanguard" => "grown_child.cave.vanguard",
            "supporthealer" or "healer" => "grown_child.cave.supporthealer",
            "cautiousfortune" or "scout" => "grown_child.cave.cautiousfortune",
            "technicalarcane" => "grown_child.cave.technicalarcane",
            "childprotected" => "grown_child.cave.childprotected",
            _ => "grown_child.cave.minerartisan"
        };

        string cottageKey = profile.BigCottageUpgraded
            ? "grown_child.progress.cottage_big"
            : (profile.BigCottageUpgradeRequested
                ? "grown_child.progress.cottage_upgrading"
                : (profile.IsIndependent ? "grown_child.progress.cottage_starter" : "grown_child.progress.cottage_home"));
        string homeSummary = I18n.Get("grown_child.ledger.home_status", new { status = I18n.Get(cottageKey) });

        string workSummary;
        if (profile.IsRancher)
        {
            int animals = GrownChildRanchService.CountOwnedAnimals(profile);
            GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false);
            GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: false);
            int coopLv = coop != null ? GrownChildRanchService.GetBuildingTier(coop, isBarn: false) : 0;
            int barnLv = barn != null ? GrownChildRanchService.GetBuildingTier(barn, isBarn: true) : 0;
            workSummary = I18n.Get("grown_child.ledger.work_rancher_tiers", new
            {
                coopLv = coopLv.ToString(),
                barnLv = barnLv.ToString(),
                animals = animals.ToString(),
                sold = profile.TotalAnimalProductsSold.ToString()
            });
            GameLocation? remoteRanchLoc = (coopLoc != null && !GrownChildRanchService.IsBuildingInCurrentTerritory(profile, coopLoc))
                ? coopLoc
                : ((barnLoc != null && !GrownChildRanchService.IsBuildingInCurrentTerritory(profile, barnLoc)) ? barnLoc : null);
            if (remoteRanchLoc != null)
            {
                string remoteLabel = LocalizeLocationName(remoteRanchLoc.NameOrUniqueName, profile);
                workSummary = $"{workSummary} ({remoteLabel})";
            }
        }
        else if (profile.IsFisher)
        {
            string rodName = GrownChildFisherService.GetLocalizedRodName(profile.FishingRodTier);
            workSummary = I18n.Get("grown_child.ledger.work_fisher", new
            {
                rod = rodName,
                caught = profile.TotalFishCaught.ToString(),
                basket = (profile.FishBasketIds?.Count ?? 0).ToString()
            });
        }
        else
        {
            int tiles = terrLoc != null
                && (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
                    || (profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty))
                ? GrownChildMiniFarmService.GetSafeMiniFarmTiles(terrLoc, profile).Count
                : GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(profile);
            workSummary = I18n.Get("grown_child.ledger.work_farmer", new
            {
                tiles = tiles.ToString(),
                seeds = profile.GetSeasonalSeedsCount(Game1.currentSeason).ToString(),
                harvests = profile.TotalCropsHarvested.ToString()
            });
        }

        int decorDone = profile.InstalledDecorStepIds?.Count ?? 0;
        string decorSummary = I18n.Get("grown_child.ledger.decor_progress", new
        {
            done = decorDone.ToString(),
            total = GrownChildHomeDecorService.TotalDecorSteps.ToString()
        });

        // v8.4.0 QoL Live Telemetry (evaluated once on snapshot build, 0 scans in Draw())
        int cropsPlanted = 0;
        int cropsReady = 0;
        if (profile.IsIndependent && terrLoc != null)
        {
            var counts = GrownChildMiniFarmService.GetMiniFarmCounts(terrLoc, profile);
            cropsPlanted = counts.Planted;
            cropsReady = counts.ReadyToHarvest;
        }

        int machinesWorking = 0;
        int machinesReady = 0;
        if (profile.IsIndependent)
        {
            CountOwnedArtisanMachineStatus(terrLoc, profile.ChildNpcId, ref machinesWorking, ref machinesReady);
            var estateIndoors = profile.Territory?.OwnedEstateBuildingIds;
            if (estateIndoors != null)
            {
                for (int ei = 0; ei < estateIndoors.Count; ei++)
                {
                    var shedLoc = Game1.getLocationFromName(estateIndoors[ei]);
                    if (shedLoc != null && !ReferenceEquals(shedLoc, terrLoc))
                        CountOwnedArtisanMachineStatus(shedLoc, profile.ChildNpcId, ref machinesWorking, ref machinesReady);
                }
            }
        }

        string pondSpeciesLabel = string.Empty;
        int pondOcc = 0;
        int pondMax = 0;
        bool pondHasOutput = false;
        if (profile.IsIndependent)
        {
            var ownedBuildings = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(profile, out _);
            var pond = ownedBuildings.OfType<FishPond>().FirstOrDefault(b => b.daysOfConstructionLeft.Value <= 0);
            if (pond != null)
            {
                pondOcc = pond.currentOccupants.Value;
                pondMax = pond.maxOccupants.Value;
                pondHasOutput = pond.output.Value != null;
                if (!string.IsNullOrWhiteSpace(pond.fishType.Value))
                {
                    var sampleFish = ItemRegistry.Create($"(O){pond.fishType.Value}", 1, 0, allowNull: true);
                    pondSpeciesLabel = !string.IsNullOrWhiteSpace(sampleFish?.DisplayName)
                        ? sampleFish.DisplayName
                        : pond.fishType.Value;
                }
            }
        }

        int forestryToday = GrownChildTerritoryWorkDirector.Instance.GetDailyForestryCount(profile.ChildNpcId);
        var bag = profile.GetBackpackSummary();
        int seedsInBag = bag.Seeds;
        int fishInBasket = bag.Fish;
        int forageInBasket = bag.Forage;
        string rodLabel = GrownChildTerritoryHelper.CanPerformFishing(profile)
            ? GrownChildFisherService.GetLocalizedRodName(profile.FishingRodTier)
            : string.Empty;
        string backpackOverviewLine = BuildBackpackDisplayLine(profile, bag, rodLabel, forEmpireTab: false);
        string backpackEmpireLine = BuildBackpackDisplayLine(profile, bag, rodLabel, forEmpireTab: true);

        string liveRouteSummary;
        if (GrownChildHouseholdRoutineService.Instance.TryGetActiveJourneySummary(profile.ChildNpcId, out string finalDestMap, out int remHops))
        {
            liveRouteSummary = I18n.Get("grown_child.qol.live.route_format", new
            {
                current = locDisplay,
                dest = LocalizeLocationName(finalDestMap, profile),
                hops = Math.Max(1, remHops).ToString()
            });
        }
        else
        {
            // Bitmap-safe separator (SpriteText / smallFont have no em-dash glyph in every language)
            liveRouteSummary = $"{locDisplay} - {liveActivity}";
        }

        var nextForecast = GrownChildEstateBuilderService.EvaluateNextBuildForecast(profile);

        return new FamilyChildSnapshot
        {
            IsGrown = true,
            Key = profile.ChildNpcId,
            DisplayName = profile.DisplayName,
            StageSubtitle = subtitle,
            Profile = profile,
            LiveNpc = npc,
            LocationDisplay = locDisplay,
            TileCoords = coords,
            LiveActivityText = liveActivity,
            LiveRouteText = routeText,
            IsWaitingAtClosedDoor = waitingDoor,
            NextStepGuidance = guidance,
            TodaySchedule = schedule,
            FriendshipHearts = hearts,
            BirthdayText = birthdayText,
            CareerDisplay = career,
            PersonalityDisplay = I18n.Get(persKey),
            CaveStyleDisplay = I18n.Get(caveKey),
            RomanceDisplay = ResolveRomanceStatusText(profile),
            HomeSummaryText = homeSummary,
            WorkSummaryText = workSummary,
            DecorSummaryText = decorSummary,
            CropsPlanted = cropsPlanted,
            CropsReady = cropsReady,
            MachinesWorking = machinesWorking,
            MachinesReady = machinesReady,
            FishPondSpeciesLabel = pondSpeciesLabel,
            FishPondOccupants = pondOcc,
            FishPondMaxOccupants = pondMax,
            FishPondHasOutput = pondHasOutput,
            ForestryTodayCount = forestryToday,
            WoodInBagCount = bag.Wood,
            StoneInBagCount = bag.Stone,
            FiberInBagCount = bag.Fiber,
            HarvestInBasketCount = bag.Harvest,
            ExtraBackpackItemsCount = bag.ExtraItems,
            SeedsInBagTotal = seedsInBag,
            FishInBasketCount = fishInBasket,
            ForageInBasketCount = forageInBasket,
            FishingRodTierLabel = rodLabel,
            BackpackOverviewLine = backpackOverviewLine,
            BackpackEmpireLine = backpackEmpireLine,
            LiveRouteSummary = liveRouteSummary,
            NextBuildForecast = nextForecast
        };
    }

    private static string BuildBackpackDisplayLine(
        GrownChildProfile profile,
        GrownChildBackpackSummary bag,
        string rodLabel,
        bool forEmpireTab)
    {
        bool needsMaterials = GrownChildResourceGatheringService.TryGetMaterialNeedForChild(
            profile, out bool needsWood, out bool needsStone, out _, out _);

        string lblWood = Capital(I18n.Get("grown_child.qol.material.wood"));
        string lblStone = Capital(I18n.Get("grown_child.qol.material.stone"));
        string lblFiber = I18n.Get("grown_child.backpack.fiber");
        string lblSeeds = I18n.Get("grown_child.backpack.seeds");
        string lblHarvest = I18n.Get("grown_child.backpack.harvest");
        string lblFish = I18n.Get("grown_child.backpack.fish");
        string lblForage = I18n.Get("grown_child.backpack.forage");
        string lblOther = I18n.Get("grown_child.backpack.other");

        var parts = new List<string>(8);

        bool showWood = forEmpireTab || needsWood || bag.Wood > 0 || profile.IsRancher || profile.IsExpansionActive;
        bool showStone = forEmpireTab || needsStone || bag.Stone > 0 || profile.IsRancher || profile.IsExpansionActive;
        bool showFiber = forEmpireTab || bag.Fiber > 0;
        bool showSeeds = bag.Seeds > 0 || (profile.IsFarmer && profile.IsIndependent);
        bool showHarvest = bag.Harvest > 0;
        bool showFish = bag.Fish > 0 || (profile.IsFisher && profile.IsIndependent);
        bool showForage = bag.Forage > 0;
        bool showOther = bag.ExtraItems > 0;

        // Prioritize materials needed for upcoming builds first, then vocation-specific inventory
        if (needsMaterials)
        {
            if (showWood) parts.Add($"{lblWood} {bag.Wood}");
            if (showStone) parts.Add($"{lblStone} {bag.Stone}");
            if (showFiber) parts.Add($"{lblFiber} {bag.Fiber}");
            if (showSeeds) parts.Add($"{lblSeeds} {bag.Seeds}");
            if (showHarvest) parts.Add($"{lblHarvest} {bag.Harvest}");
            if (showFish) parts.Add($"{lblFish} {bag.Fish}");
            if (showForage) parts.Add($"{lblForage} {bag.Forage}");
            if (showOther) parts.Add($"{lblOther} {bag.ExtraItems}");
        }
        else if (profile.IsFisher)
        {
            if (showFish) parts.Add($"{lblFish} {bag.Fish}");
            if (!forEmpireTab && !string.IsNullOrWhiteSpace(rodLabel)) parts.Add(rodLabel);
            if (showWood) parts.Add($"{lblWood} {bag.Wood}");
            if (showStone) parts.Add($"{lblStone} {bag.Stone}");
            if (showFiber) parts.Add($"{lblFiber} {bag.Fiber}");
            if (showSeeds) parts.Add($"{lblSeeds} {bag.Seeds}");
            if (showHarvest) parts.Add($"{lblHarvest} {bag.Harvest}");
            if (showForage) parts.Add($"{lblForage} {bag.Forage}");
            if (showOther) parts.Add($"{lblOther} {bag.ExtraItems}");
        }
        else if (profile.IsFarmer)
        {
            if (showSeeds) parts.Add($"{lblSeeds} {bag.Seeds}");
            if (showHarvest) parts.Add($"{lblHarvest} {bag.Harvest}");
            if (showWood) parts.Add($"{lblWood} {bag.Wood}");
            if (showStone) parts.Add($"{lblStone} {bag.Stone}");
            if (showFiber) parts.Add($"{lblFiber} {bag.Fiber}");
            if (showFish) parts.Add($"{lblFish} {bag.Fish}");
            if (showForage) parts.Add($"{lblForage} {bag.Forage}");
            if (showOther) parts.Add($"{lblOther} {bag.ExtraItems}");
        }
        else
        {
            if (showWood) parts.Add($"{lblWood} {bag.Wood}");
            if (showStone) parts.Add($"{lblStone} {bag.Stone}");
            if (showFiber) parts.Add($"{lblFiber} {bag.Fiber}");
            if (showSeeds) parts.Add($"{lblSeeds} {bag.Seeds}");
            if (showHarvest) parts.Add($"{lblHarvest} {bag.Harvest}");
            if (showFish) parts.Add($"{lblFish} {bag.Fish}");
            if (showForage) parts.Add($"{lblForage} {bag.Forage}");
            if (showOther) parts.Add($"{lblOther} {bag.ExtraItems}");
        }

        if (parts.Count == 0)
            return I18n.Get("grown_child.backpack.empty");

        int maxParts = forEmpireTab ? 7 : 5;
        if (parts.Count > maxParts)
            parts.RemoveRange(maxParts, parts.Count - maxParts);

        return I18n.Get("grown_child.backpack.prefix", new { items = string.Join(" | ", parts) });
    }

    /// <summary>These words are also used in the middle of a sentence, and here they begin one.</summary>
    private static string Capital(string word) => word.Length == 0 ? word : char.ToUpper(word[0]) + word[1..];

    private static void CountOwnedArtisanMachineStatus(GameLocation? loc, string childNpcId, ref int working, ref int ready)
    {
        if (loc?.objects == null || loc.objects.Length == 0 || string.IsNullOrWhiteSpace(childNpcId))
            return;

        foreach (var kv in loc.objects.Pairs)
        {
            var obj = kv.Value;
            if (!GrownChildTerritoryHelper.IsChildOwnedMachine(obj, childNpcId))
                continue;
            if (obj.readyForHarvest.Value && obj.heldObject.Value != null)
                ready++;
            else if (obj.MinutesUntilReady > 0 && obj.heldObject.Value != null)
                working++;
        }
    }

    public static string LocalizeLocationName(string? mapName, GrownChildProfile? profile = null)
    {
        if (string.IsNullOrWhiteSpace(mapName))
            return I18n.Get("grown_child.family_hub.loc.unknown");

        if (profile != null)
        {
            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && string.Equals(mapName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
            {
                return I18n.Get("grown_child.family_hub.loc.child_cottage", new { childName = profile.DisplayName });
            }
            if (!string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName)
                && string.Equals(mapName, profile.AssignedCoopIndoorsName, StringComparison.OrdinalIgnoreCase))
            {
                string coopKey = profile.CoopTier switch
                {
                    >= 3 => "grown_child.ledger.detail.deluxe_coop",
                    2 => "grown_child.ledger.detail.big_coop",
                    _ => "grown_child.ledger.detail.coop"
                };
                return I18n.Get(coopKey);
            }
            if (!string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName)
                && string.Equals(mapName, profile.AssignedBarnIndoorsName, StringComparison.OrdinalIgnoreCase))
            {
                string barnKey = profile.BarnTier switch
                {
                    >= 3 => "grown_child.ledger.detail.deluxe_barn",
                    2 => "grown_child.ledger.detail.big_barn",
                    _ => "grown_child.ledger.detail.barn"
                };
                return I18n.Get(barnKey);
            }
        }

        if (mapName.StartsWith("Cabin", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.family_hub.loc.farmhouse");

        return mapName.ToLowerInvariant() switch
        {
            "farm" => I18n.Get("grown_child.family_hub.loc.farm"),
            "farmhouse" => I18n.Get("grown_child.family_hub.loc.farmhouse"),
            "busstop" => I18n.Get("grown_child.family_hub.loc.busstop"),
            "town" => I18n.Get("grown_child.family_hub.loc.town"),
            "seedshop" => I18n.Get("grown_child.family_hub.loc.seedshop"),
            "jojamart" => I18n.Get("grown_child.family_hub.loc.jojamart"),
            "sciencehouse" => I18n.Get("grown_child.family_hub.loc.sciencehouse"),
            "animalshop" => I18n.Get("grown_child.family_hub.loc.animalshop"),
            "forest" => I18n.Get("grown_child.family_hub.loc.forest"),
            "mountain" => I18n.Get("grown_child.family_hub.loc.mountain"),
            "beach" => I18n.Get("grown_child.family_hub.loc.beach"),
            "fishshop" => I18n.Get("grown_child.family_hub.loc.fishshop"),
            "backwoods" => I18n.Get("grown_child.family_hub.loc.backwoods"),
            "archaeologyhouse" => I18n.Get("grown_child.family_hub.loc.archaeologyhouse"),
            "saloon" => I18n.Get("grown_child.family_hub.loc.saloon"),
            "islandwest" or "islandsouth" or "islandfarmhouse" => I18n.Get("grown_child.territory.opt_ginger_island"),
            // External / expansion maps: never show raw ids (underscores, "Custom_" prefixes).
            _ => GrownChildTerritoryHelper.ResolveLocationDisplayLabel(Game1.getLocationFromName(mapName), mapName)
        };
    }

    public string ResolveLiveActivityText(GrownChildProfile profile, NPC? npc, out string routeText, out bool waitingDoor)
    {
        routeText = string.Empty;
        waitingDoor = false;

        if (profile == null)
            return I18n.Get("grown_child.family_hub.act.resting_home");

        if (Execution.NpcActionExecutor.Instance.IsManagedCompanion(profile.ChildNpcId))
            return I18n.Get("grown_child.family_hub.act.accompanying");

        if (GrownChildApproachService.Instance.IsChildApproaching(profile.ChildNpcId)
            || GrownChildParentHelpReactionService.Instance.IsChildReactingToParentHelp(profile.ChildNpcId))
            return I18n.Get("grown_child.family_hub.act.approaching_parent");

        var journey = GrownChildHouseholdRoutineService.Instance.GetActiveJourneyDebugInfo(profile.ChildNpcId);
        if (journey.Active)
        {
            waitingDoor = journey.WaitingAtClosedDoor;
            if (!string.IsNullOrWhiteSpace(journey.RemainingMapsSummary))
            {
                var localizedLegs = journey.RemainingMapsSummary
                    .Split(new[] { "->" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => LocalizeLocationName(s.Trim(), profile))
                    .ToList();
                routeText = string.Join(" -> ", localizedLegs);
            }

            string? lastLeg = !string.IsNullOrWhiteSpace(journey.RemainingMapsSummary)
                ? journey.RemainingMapsSummary.Split(new[] { "->" }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim()
                : null;
            string destName = !string.IsNullOrWhiteSpace(lastLeg)
                ? LocalizeLocationName(lastLeg, profile)
                : LocalizeLocationName(journey.CurrentNextMap, profile);

            if (journey.WaitingAtClosedDoor)
                return I18n.Get("grown_child.family_hub.act.waiting_door", new { dest = destName });

            return I18n.Get("grown_child.family_hub.act.walking_to", new { dest = destName });
        }

        if (GrownChildMiniFarmService.Instance.HasActivePhysicalOrder(profile.ChildNpcId))
        {
            return profile.IsIndependent
                ? I18n.Get("grown_child.family_hub.act.tending_minifarm")
                : I18n.Get("grown_child.family_hub.act.helping_parent_farm");
        }

        if (GrownChildRanchService.Instance.HasActivePhysicalOrder(profile.ChildNpcId))
            return I18n.Get("grown_child.family_hub.act.tending_animals");

        if (GrownChildFisherService.Instance.HasActivePhysicalOrder(profile.ChildNpcId))
        {
            string locNameNow = npc?.currentLocation?.NameOrUniqueName ?? "Beach";
            return I18n.Get("grown_child.family_hub.act.fishing_at", new { loc = LocalizeLocationName(locNameNow, profile) });
        }

        if (GrownChildResourceGatheringService.Instance.TryGetActiveOrderActivityTag(profile.ChildNpcId, out string activeGatherTag))
            return LocalizeActivityTag(activeGatherTag, npc?.currentLocation?.NameOrUniqueName, profile);

        // v8.4.0: clearing natural obstacles of the expansion zone (physical order or recent offscreen batch)
        if (GrownChildTerritoryWorkDirector.Instance.IsPreparingExpansionZone(profile.ChildNpcId))
        {
            return I18n.Get("grown_child.family_hub.act.preparing_zone", new
            {
                loc = LocalizeLocationName(profile.EffectiveTerritoryLocationName, profile)
            });
        }

        if (npc?.currentLocation != null)
        {
            string cur = npc.currentLocation.NameOrUniqueName ?? string.Empty;
            if (string.Equals(cur, "SeedShop", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cur, "JojaMart", StringComparison.OrdinalIgnoreCase))
                return I18n.Get("grown_child.family_hub.act.buying_seeds");
            if (string.Equals(cur, "AnimalShop", StringComparison.OrdinalIgnoreCase))
                return I18n.Get("grown_child.family_hub.act.visiting_marnie");
            if (string.Equals(cur, "ScienceHouse", StringComparison.OrdinalIgnoreCase))
                return I18n.Get("grown_child.family_hub.act.visiting_robin");
            if (string.Equals(cur, "FishShop", StringComparison.OrdinalIgnoreCase))
                return I18n.Get("grown_child.family_hub.act.visiting_willy");
        }

        var stop = GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(profile, Game1.timeOfDay);
        return LocalizeActivityTag(stop.ActivityTag, stop.LocationName, profile);
    }

    public string ResolveNextStepGuidance(GrownChildProfile profile, Farmer? owner)
    {
        if (profile == null)
            return string.Empty;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var activeOwner = owner ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;

        // Priority 1: Not independent yet -> days countdown to Cottage request
        if (!profile.IsIndependent)
        {
            int daysGrown = Math.Max(0, Game1.Date.TotalDays - profile.GrownOnTotalDay);
            int reqDays = GrownChildIndependenceService.GetConfiguredDaysBeforeIndependence();
            int daysLeft = Math.Max(0, reqDays - daysGrown);
            if (profile.IndependenceApproved)
            {
                return I18n.Get("grown_child.family_hub.guide.build_cottage_robin", new { childName = profile.DisplayName });
            }
            if (daysLeft <= 0)
            {
                return I18n.Get("grown_child.family_hub.guide.ready_for_cottage", new
                {
                    childName = profile.DisplayName,
                    daysGrown = daysGrown.ToString(),
                    reqDays = reqDays.ToString()
                });
            }
            return I18n.Get("grown_child.family_hub.guide.year1_countdown", new
            {
                childName = profile.DisplayName,
                daysGrown = daysGrown.ToString(),
                reqDays = reqDays.ToString(),
                daysLeft = daysLeft.ToString()
            });
        }

        // Priority 2: Independent but Thank-You scene not played yet
        if (!profile.ThankYouScenePlayed)
        {
            return I18n.Get("grown_child.family_hub.guide.thank_you_pending", new { childName = profile.DisplayName });
        }

        // Priority 2B (v9.0): previous territory map no longer exists (map mod removed) -> ask for a new territory
        if (!string.IsNullOrWhiteSpace(profile.Territory?.OrphanedLocationName))
        {
            return I18n.Get("grown_child.hub.guide.orphaned_territory", new
            {
                childName = profile.DisplayName,
                location = profile.Territory!.OrphanedLocationName
            });
        }

        // Priority 3: Farmer has not answered farm-zone question yet
        if (profile.IsFarmer && !profile.FarmZonePrompted)
        {
            return I18n.Get("grown_child.family_hub.guide.farm_zone_pending", new { childName = profile.DisplayName });
        }

        // Priority 4: Active Robin errand pending (honest notice if Robin is closed today/already closed for the day)
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
        {
            if (!GrownChildHouseholdRoutineService.IsRobinStillOpenLaterToday())
            {
                return I18n.Get("grown_child.hub.guide.robin_closed_wait", new { childName = profile.DisplayName });
            }
            return I18n.Get("grown_child.family_hub.guide.robin_errand_active", new { childName = profile.DisplayName });
        }

        // Priority 5: Any Robin construction or upgrade currently underway (Cottage, Coop, Barn, or Estate building)
        if (TryGetActiveRobinConstruction(profile, out string activeBuildingName, out int constructionDaysLeft))
        {
            return I18n.Get("grown_child.hub.guide.robin_building_named", new
            {
                building = activeBuildingName,
                childName = profile.DisplayName,
                daysLeft = constructionDaysLeft.ToString()
            });
        }

        // Priority 5B: Finished Coop/Barn awaiting real linear animal purchase at Marnie's Ranch (Wed-Sun 09:00-16:00)
        if (GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out string pendingMarnieKind))
        {
            string marnieBuilding = I18n.Get(
                string.Equals(pendingMarnieKind, "Barn", StringComparison.OrdinalIgnoreCase)
                    ? "grown_child.ranch_place.building.barn"
                    : "grown_child.ranch_place.building.coop");
            string key = GrownChildHouseholdRoutineService.IsMarnieOpenToday() && Game1.timeOfDay < 1600
                ? "grown_child.hub.guide.marnie_buy_today"
                : "grown_child.hub.guide.marnie_closed_wait";
            return I18n.Get(key, new
            {
                childName = profile.DisplayName,
                building = marnieBuilding
            });
        }

        if (GrownChildRanchService.TryGetNextNeededMarnieAnimal(profile, out string savingMarnieKind, out _, out int neededAnimalCost, out bool isStarterAnimal)
            && isStarterAnimal)
        {
            string marnieBuilding = I18n.Get(
                string.Equals(savingMarnieKind, "Barn", StringComparison.OrdinalIgnoreCase)
                    ? "grown_child.ranch_place.building.barn"
                    : "grown_child.ranch_place.building.coop");
            return I18n.Get("grown_child.hub.guide.marnie_saving_animal", new
            {
                childName = profile.DisplayName,
                building = marnieBuilding,
                savings = profile.SavingsGold.ToString("N0"),
                cost = neededAnimalCost.ToString("N0")
            });
        }

        // Priority 6: Farmer out of seasonal seeds & cannot afford cheapest seed (skip in Winter unless all-season territory!)
        if (profile.IsFarmer && (!Game1.IsWinter || GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc)))
        {
            string seedSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc) && Game1.IsWinter
                ? "summer"
                : Game1.currentSeason;
            int cheapSeed = GrownChildEconomyService.GetCheapestSeasonalSeedPrice(seedSeason, isJojaMart: false, activeOwner);
            if (profile.SavingsGold < cheapSeed && profile.GetSeasonalSeedsCount(seedSeason) <= 0)
            {
                return I18n.Get("grown_child.family_hub.guide.low_funds_seeds", new
                {
                    childName = profile.DisplayName,
                    savings = profile.SavingsGold.ToString("N0")
                });
            }
        }

        // Priority 6A0 (v9.1.1 Q02): Rancher who sold the ranch but kept the career: honest orchard + savings guide
        if (profile.IsLiquidatedRancher && !profile.IsExpansionActive)
        {
            return I18n.Get("grown_child.hub.guide.rancher_liquidated", new
            {
                childName = profile.DisplayName,
                location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName)
            });
        }

        // Priority 6A1 (v9.1.1 Q06): Fisher on a map with no water and no route to the valley fishes at the Beach (backup)
        if (profile.IsFisher && profile.IsIndependent && GrownChildFisherService.IsIsolatedWithoutFishableWater(terrLoc))
        {
            return I18n.Get("grown_child.hub.guide.fisher_backup_beach", new
            {
                childName = profile.DisplayName,
                location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName)
            });
        }

        // Priority 6A2 (v9.1.1 Q05): a farming child living in an existing (borrowed) house never fills it with indoor pots;
        // in winter on a non-tropical map the garden simply rests until spring. Say so instead of looking idle.
        if (profile.IsIndependent
            && Game1.IsWinter
            && profile.Territory?.UsesExistingHouse == true
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && !GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc))
        {
            return I18n.Get("grown_child.hub.guide.farmer_winter_existing_house", new
            {
                childName = profile.DisplayName,
                location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName)
            });
        }

        // Priority 6A (v9.1.0): Rancher on a non-buildable territory — NEVER suggest Move Building!
        if (profile.IsRancher && terrLoc != null && !terrLoc.IsBuildableLocation())
        {
            string terrLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
            if (GrownChildRanchService.CanManageNonBuildableRanch(profile, out var nbRemoteLoc, out _, out _) && nbRemoteLoc != null)
            {
                string oldLocLabel = LocalizeLocationName(nbRemoteLoc.NameOrUniqueName, profile);
                bool workshop = GrownChildRanchService.IsArtisanWorkshopMode(profile);
                // v9.1.1 (Q07): a workshop without live animals is reported honestly (no "ranch workshop" claims)
                string guideKey = workshop && GrownChildRanchService.CountOwnedAnimals(profile) <= 0
                    ? "grown_child.hub.guide.rancher_workshop_no_animals"
                    : workshop
                        ? "grown_child.hub.guide.rancher_non_buildable_workshop"
                        : "grown_child.hub.guide.rancher_non_buildable_manage";
                return I18n.Get(guideKey, new
                {
                    childName = profile.DisplayName,
                    oldLocation = oldLocLabel,
                    location = terrLabel
                });
            }

            if (GrownChildRanchService.FindOwnedCoop(profile) == null)
            {
                return I18n.Get("grown_child.hub.guide.rancher_non_buildable", new
                {
                    childName = profile.DisplayName,
                    location = terrLabel
                });
            }
        }

        return ResolveNextStepGuidanceLate(profile, owner, terrLoc);
    }

    /// <summary>Second half of <see cref="ResolveNextStepGuidance"/>: priorities 6A2 onwards.</summary>
    private string ResolveNextStepGuidanceLate(GrownChildProfile profile, Farmer? owner, GameLocation? terrLoc)
    {
        // Priority 6A2: Rancher moved to a buildable territory whose existing Coop/Barn are still on another map (e.g. Farm)
        if (profile.IsRancher && terrLoc != null && terrLoc.IsBuildableLocation()
            && !GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Coop", out _, out _, currentTerritoryOnly: true)
            && !GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Barn", out _, out _, currentTerritoryOnly: true))
        {
            GameLocation? remoteLoc = null;
            if (GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Coop", out var rCoopLoc, out _, currentTerritoryOnly: false))
                remoteLoc = rCoopLoc;
            else if (GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Barn", out var rBarnLoc, out _, currentTerritoryOnly: false))
                remoteLoc = rBarnLoc;

            if (remoteLoc != null && !GrownChildRanchService.IsBuildingInCurrentTerritory(profile, remoteLoc))
            {
                return I18n.Get("grown_child.hub.guide.rancher_buildings_remote", new
                {
                    childName = profile.DisplayName,
                    oldLocation = LocalizeLocationName(remoteLoc.NameOrUniqueName, profile),
                    location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName)
                });
            }
        }

        // Priority 6B: Rancher in buildable territory without their first Coop yet (honest goal instead of "0 animals")
        if (profile.IsRancher && terrLoc != null && terrLoc.IsBuildableLocation()
            && GrownChildRanchService.FindOwnedCoop(profile) == null)
        {
            GrownChildRanchService.GetRanchBuildCostsAndShortfall(
                profile, "Coop",
                out int reqG, out int reqW, out int reqS,
                out int missG, out int missW, out int missS);
            string fullCost = GrownChildRanchService.FormatResourceList(reqG, reqW, reqS);
            if (missG == 0 && missW == 0 && missS == 0)
            {
                return I18n.Get("grown_child.hub.guide.rancher_coop_ready", new
                {
                    childName = profile.DisplayName,
                    cost = fullCost
                });
            }
            return I18n.Get("grown_child.hub.guide.rancher_coop_saving", new
            {
                childName = profile.DisplayName,
                cost = fullCost,
                missing = GrownChildRanchService.FormatResourceList(missG, missW, missS)
            });
        }

        // Priority 7: Reached Big Cottage savings goal (only when using a buildable ChildCottage, not IslandFarmHouse)
        int bigGoal = GrownChildEconomyService.GetConfiguredBigCottageGoal();
        if (!profile.BigCottageUpgraded && profile.Territory?.UsesExistingHouse != true && profile.SavingsGold >= bigGoal)
        {
            return I18n.Get("grown_child.family_hub.guide.big_cottage_ready", new
            {
                childName = profile.DisplayName,
                goal = bigGoal.ToString("N0")
            });
        }

        // Priority 8: Courtship or Wedding underway (Stage 1 keeps partner identity secret!)
        if (!string.IsNullOrWhiteSpace(profile.PartnerNpcId) && profile.CourtshipStage is >= 2 and <= 3)
        {
            var pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
            string partnerName = pNpc?.displayName ?? profile.PartnerNpcId;
            if (profile.CourtshipStage == 3)
            {
                int weddingDays = Math.Max(0, profile.WeddingScheduledTotalDay - Game1.Date.TotalDays);
                return weddingDays <= 1
                    ? I18n.Get("grown_child.family_hub.guide.wedding_soon", new { childName = profile.DisplayName, partnerName })
                    : I18n.Get("grown_child.family_hub.guide.wedding_days", new { childName = profile.DisplayName, partnerName, daysLeft = weddingDays.ToString() });
            }
            return I18n.Get("grown_child.family_hub.guide.courtship", new
            {
                childName = profile.DisplayName,
                partnerName,
                visits = profile.CourtshipVisitsCompleted.ToString()
            });
        }

        // Priority 8B: Rancher Stage 3+ ready for or saving toward Barn (once Coop is built)
        if (profile.IsRancher && profile.GrowthStage >= 3 && terrLoc != null && terrLoc.IsBuildableLocation()
            && GrownChildRanchService.FindOwnedCoop(profile) != null
            && GrownChildRanchService.FindOwnedBarn(profile) == null)
        {
            GrownChildRanchService.GetRanchBuildCostsAndShortfall(
                profile, "Barn",
                out int reqG, out int reqW, out int reqS,
                out int missG, out int missW, out int missS);
            string fullCost = GrownChildRanchService.FormatResourceList(reqG, reqW, reqS);
            if (missG == 0 && missW == 0 && missS == 0)
            {
                return I18n.Get("grown_child.hub.guide.rancher_barn_ready", new
                {
                    childName = profile.DisplayName,
                    cost = fullCost
                });
            }
            return I18n.Get("grown_child.hub.guide.rancher_barn_saving", new
            {
                childName = profile.DisplayName,
                cost = fullCost,
                missing = GrownChildRanchService.FormatResourceList(missG, missW, missS)
            });
        }

        // Priority 8C: Fisher saving for or ready to upgrade Fishing Rod at Willy's FishShop
        if (profile.IsFisher)
        {
            int curRodTier = Math.Clamp(profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3);
            if (curRodTier < 2 || (curRodTier == 2 && profile.GrowthStage >= 3))
            {
                int nextRodTier = curRodTier < 2 ? 2 : 3;
                int rodCost = nextRodTier == 2
                    ? GrownChildFisherService.FiberglassRodCostGold
                    : GrownChildFisherService.IridiumRodCostGold;
                string nextRodName = GrownChildFisherService.GetLocalizedRodName(nextRodTier);
                if (profile.SavingsGold >= rodCost)
                {
                    return I18n.Get("grown_child.hub.guide.fisher_rod_ready", new
                    {
                        childName = profile.DisplayName,
                        savings = profile.SavingsGold.ToString("N0"),
                        rod = nextRodName,
                        cost = rodCost.ToString("N0")
                    });
                }
                return I18n.Get("grown_child.hub.guide.fisher_rod_saving", new
                {
                    childName = profile.DisplayName,
                    savings = profile.SavingsGold.ToString("N0"),
                    rod = nextRodName,
                    cost = rodCost.ToString("N0")
                });
            }
        }

        // Priority 9: Healthy normal operation summary
        int decorDone = profile.InstalledDecorStepIds?.Count ?? 0;
        if (profile.IsRancher)
        {
            int animals = GrownChildRanchService.CountOwnedAnimals(profile);
            return I18n.Get("grown_child.family_hub.guide.normal_rancher", new
            {
                childName = profile.DisplayName,
                savings = profile.SavingsGold.ToString("N0"),
                animals = animals.ToString(),
                decorDone = decorDone.ToString(),
                decorTotal = GrownChildHomeDecorService.TotalDecorSteps.ToString()
            });
        }

        if (profile.IsFisher)
        {
            return I18n.Get("grown_child.family_hub.next.fisher", new
            {
                childName = profile.DisplayName,
                savings = profile.SavingsGold.ToString("N0"),
                caught = profile.TotalFishCaught.ToString(),
                rod = GrownChildFisherService.GetLocalizedRodName(profile.FishingRodTier),
                decorDone = decorDone.ToString(),
                decorTotal = GrownChildHomeDecorService.TotalDecorSteps.ToString()
            });
        }

        int safePlots = terrLoc != null ? GrownChildMiniFarmService.GetSafeMiniFarmTiles(terrLoc, profile).Count : 0;
        return I18n.Get("grown_child.family_hub.guide.normal_farmer", new
        {
            childName = profile.DisplayName,
            savings = profile.SavingsGold.ToString("N0"),
            plots = safePlots.ToString(),
            decorDone = decorDone.ToString(),
            decorTotal = GrownChildHomeDecorService.TotalDecorSteps.ToString()
        });
    }

    public List<FamilyScheduleBlock> BuildTodayScheduleSummary(GrownChildProfile profile, Farmer? owner)
    {
        var blocks = new List<FamilyScheduleBlock>();
        if (profile == null)
            return blocks;

        int[] sampleTimes = { 600, 630, 800, 900, 1030, 1130, 1230, 1430, 1600, 1730, 2130 };
        var routine = GrownChildHouseholdRoutineService.Instance;

        int activeIdx = -1;
        for (int i = 0; i < sampleTimes.Length; i++)
        {
            int t = sampleTimes[i];
            var stop = routine.ResolveScheduledStop(profile, t);
            string locLabel = LocalizeLocationName(stop.LocationName, profile);
            string actLabel = LocalizeActivityTag(stop.ActivityTag, stop.LocationName, profile);

            // Deduplicate consecutive identical location+activity pairs while keeping key time milestones
            if (blocks.Count > 0
                && string.Equals(blocks[blocks.Count - 1].LocationName, locLabel, StringComparison.Ordinal)
                && string.Equals(blocks[blocks.Count - 1].ActivityText, actLabel, StringComparison.Ordinal)
                && t != 2130)
            {
                if (Game1.timeOfDay >= t)
                    activeIdx = blocks.Count - 1;
                continue;
            }

            blocks.Add(new FamilyScheduleBlock
            {
                TimeLabel = FormatTimeOfDay(t),
                LocationName = locLabel,
                ActivityText = actLabel,
                IsCurrent = false
            });

            if (Game1.timeOfDay >= t)
                activeIdx = blocks.Count - 1;
        }

        if (activeIdx >= 0 && activeIdx < blocks.Count)
            blocks[activeIdx].IsCurrent = true;
        else if (blocks.Count > 0)
            blocks[0].IsCurrent = true;

        return blocks;
    }

    private string? BuildMorningDigestIfNotable(Farmer owner)
    {
        foreach ((string what, int every, string text) in MorningNews(owner))
        {
            if (News.IsNew(owner, what, every))
                return text;
        }
        return null;
    }

    /// <summary>What there is to say this morning, the most important first, with how many days it waits before it is said again.</summary>
    private IEnumerable<(string What, int Every, string Text)> MorningNews(Farmer owner)
    {
        var snapshots = GetFamilySnapshots(owner);
        if (snapshots.Count == 0)
            yield break;

        // 1. Vanilla child ready to grow or <= 3 days away
        foreach (var snap in snapshots)
        {
            if (snap.IsGrown || snap.IsDeferredToday)
                continue;
            if (snap.DaysUntilGrowth <= 0)
                yield return ("grows:" + snap.DisplayName, 3, I18n.Get("grown_child.digest.toddler_ready", new { childName = snap.DisplayName }));
            else if (snap.DaysUntilGrowth <= 3)
                yield return ($"soon{snap.DaysUntilGrowth}:{snap.DisplayName}", 7, I18n.Get("grown_child.digest.toddler_soon", new { childName = snap.DisplayName, days = snap.DaysUntilGrowth.ToString() }));
        }

        // 2. Grown children notable milestones
        foreach (var snap in snapshots)
        {
            if (!snap.IsGrown || snap.Profile == null)
                continue;
            var p = snap.Profile;

            if (p.IsIndependent && !p.ThankYouScenePlayed)
                yield return ("cottage:" + p.DisplayName, 3, I18n.Get("grown_child.digest.cottage_ready", new { childName = p.DisplayName }));

            if (p.BigCottageUpgraded && !p.BigCottageCelebrationPlayed)
                yield return ("bighouse:" + p.DisplayName, 60, I18n.Get("grown_child.digest.big_cottage_done", new { childName = p.DisplayName }));

            if (GrownChildExpansionService.IsEligibleForExpansionProposal(p))
                yield return ("grow:" + p.DisplayName, 7, I18n.Get("grown_child.qol.digest.expansion_ready", new { childName = p.DisplayName }));

            if (p.IsExpansionActive
                && p.Territory != null
                && p.Territory.LastAutonomousBuildTotalDay > 0
                && (Game1.Date.TotalDays - p.Territory.LastAutonomousBuildTotalDay) <= 2)
            {
                var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
                string locLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, p.EffectiveTerritoryLocationName);
                yield return ("built:" + p.DisplayName, 3, I18n.Get("grown_child.qol.digest.estate_built", new { childName = p.DisplayName, location = locLabel }));
            }

            if (!p.IsIndependent && !p.IndependenceApproved && !p.IndependenceDeclinedStayHome)
            {
                int daysGrown = Math.Max(0, Game1.Date.TotalDays - p.GrownOnTotalDay);
                int reqDays = GrownChildIndependenceService.GetConfiguredDaysBeforeIndependence();
                if (daysGrown >= reqDays)
                    yield return ("leaves:" + p.DisplayName, 3, I18n.Get("grown_child.digest.independence_ready", new { childName = p.DisplayName }));
            }

            int bigGoal = GrownChildEconomyService.GetConfiguredBigCottageGoal();
            if (p.IsIndependent && !p.BigCottageUpgraded && !p.BigCottageUpgradeRequested && p.SavingsGold >= bigGoal)
                yield return ("saved:" + p.DisplayName, 7, I18n.Get("grown_child.digest.big_cottage_goal", new { childName = p.DisplayName, goal = bigGoal.ToString("N0") }));

            if (p.IsIndependent && p.IsFarmer && p.FarmZonePrompted && !Game1.IsWinter)
            {
                int cheapSeed = GrownChildEconomyService.GetCheapestSeasonalSeedPrice(Game1.currentSeason, isJojaMart: false, owner);
                if (p.SavingsGold < cheapSeed && p.GetSeasonalSeedsCount(Game1.currentSeason) <= 0)
                    yield return ("poor:" + p.DisplayName, 7, I18n.Get("grown_child.digest.low_funds", new { childName = p.DisplayName }));
            }
        }
    }

    private static bool TryGetActiveRobinConstruction(GrownChildProfile profile, out string buildingName, out int daysLeft)
    {
        buildingName = string.Empty;
        daysLeft = 0;
        int maxDays = 0;
        Building? active = null;

        void Consider(Building? b)
        {
            if (b == null)
                return;
            int d = Math.Max(b.daysOfConstructionLeft.Value, b.daysUntilUpgrade.Value);
            if (d > maxDays)
            {
                maxDays = d;
                active = b;
            }
        }

        Consider(GrownChildIndependenceService.FindAssignedCottageBuilding(profile));
        Consider(GrownChildRanchService.FindOwnedCoop(profile));
        Consider(GrownChildRanchService.FindOwnedBarn(profile));

        var ownedBuildings = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(profile, out _);
        for (int i = 0; i < ownedBuildings.Count; i++)
            Consider(ownedBuildings[i]);

        if (active == null || maxDays <= 0)
            return false;

        daysLeft = maxDays;
        buildingName = !string.IsNullOrWhiteSpace(active.upgradeName.Value)
            ? GrownChildEstateBuilderService.GetLocalizedKindName(active.upgradeName.Value)
            : GrownChildEstateBuilderService.GetLocalizedBuildingName(active);
        return true;
    }

    private static string ResolveRomanceStatusText(GrownChildProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.PartnerNpcId) || profile.CourtshipStage <= 0)
            return I18n.Get("grown_child.ledger.romance.single");

        var pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        string partnerName = pNpc?.displayName ?? profile.PartnerNpcId;

        return profile.CourtshipStage switch
        {
            1 => I18n.Get("grown_child.ledger.romance.courting_secret"),
            2 => I18n.Get("grown_child.ledger.romance.courting", new { partnerName }),
            3 => I18n.Get("grown_child.ledger.romance.engaged", new { partnerName }),
            _ => I18n.Get("grown_child.ledger.romance.married", new { partnerName })
        };
    }

    /// <summary>
    /// v9.0.0 "Caring for their animals" only when the child really owns a Coop or Barn; a Rancher still without any
    /// animal building is shown preparing / clearing the territory instead.
    /// </summary>
    private static string ResolveRanchMorningActivityText(GrownChildProfile profile)
    {
        if (GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Coop", out _, out _, currentTerritoryOnly: true)
            || GrownChildRanchService.TryResolveOwnedRanchBuilding(profile, "Barn", out _, out _, currentTerritoryOnly: true))
            return I18n.Get("grown_child.family_hub.act.tending_animals");

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (GrownChildTerritoryWorkDirector.Instance.HasPendingZoneClearingWork(terrLoc, profile))
            return I18n.Get("grown_child.family_hub.act.clearing_zone");

        return I18n.Get("grown_child.family_hub.act.porch_air");
    }

    private static string LocalizeActivityTag(string? tag, string? locName, GrownChildProfile profile)
    {
        return (tag ?? string.Empty).ToLowerInvariant() switch
        {
            "robin_errand" or GrownChildRobinMaterialsService.ActivityTag => I18n.Get("grown_child.family_hub.act.visiting_robin"),
            "shopping_seeds" => I18n.Get("grown_child.family_hub.act.buying_seeds"),
            "shopping_marnie" => I18n.Get("grown_child.family_hub.act.visiting_marnie"),
            "shop_counter" => I18n.Get("grown_child.family_hub.act.keeping_shop"),
            "visiting_willy" => I18n.Get("grown_child.family_hub.act.visiting_willy"),
            "gathering_wood_forest" => I18n.Get("grown_child.family_hub.act.gathering_wood_forest"),
            "gathering_stone_quarry" => I18n.Get("grown_child.family_hub.act.gathering_stone_quarry"),
            "gathering_stone_mountain" => I18n.Get("grown_child.family_hub.act.gathering_stone_mountain"),
            "fishing_spot" => I18n.Get("grown_child.family_hub.act.fishing_at", new { loc = LocalizeLocationName(locName ?? "Beach", profile) }),
            "fisher_bin_return" => I18n.Get("grown_child.family_hub.act.porch_air"),
            "minifarm_morning" or "minifarm_rain" or "minifarm_afternoon" => I18n.Get("grown_child.family_hub.act.tending_minifarm"),
            "zone_clearing" => I18n.Get("grown_child.family_hub.act.clearing_zone"),
            "ranch_morning" => ResolveRanchMorningActivityText(profile),
            "farm_help" or "farm_chores" or "year1_farm_chores" or "year1_parent_chores" => I18n.Get("grown_child.family_hub.act.helping_parent_farm"),
            "bedtime" => I18n.Get("grown_child.family_hub.act.sleeping_home"),
            "cottage_morning" or "cottage_evening" or "cottage_rain" or "cottage_rain_evening" or "cottage_winter" => I18n.Get("grown_child.family_hub.act.resting_cottage"),
            "cottage_porch" => I18n.Get("grown_child.family_hub.act.porch_air"),
            "outing_friend" => I18n.Get("grown_child.family_hub.act.visiting_friend", new { loc = LocalizeLocationName(locName ?? "Town", profile) }),
            "winter_walk" => I18n.Get("grown_child.family_hub.act.winter_walk", new { loc = LocalizeLocationName(locName ?? "Forest", profile) }),
            "bootstrap_forage" => I18n.Get("grown_child.radar.bootstrap_foraging", new { loc = LocalizeLocationName(locName ?? "Forest", profile) }),
            "bootstrap_forage_return" => I18n.Get("grown_child.radar.bootstrap_returning"),
            "home_morning" or "home_evening" or "home_rain" or "home_breakfast" or "home_rainy_tv" or "home_afternoon_tv" => I18n.Get("grown_child.family_hub.act.resting_home"),
            _ => !string.IsNullOrWhiteSpace(locName)
                ? I18n.Get("grown_child.family_hub.act.outing_at", new { loc = LocalizeLocationName(locName, profile) })
                : I18n.Get("grown_child.family_hub.act.resting_home")
        };
    }

    private static string FormatTimeOfDay(int timeOfDay)
    {
        int hour = timeOfDay / 100;
        int min = timeOfDay % 100;
        return $"{hour:00}:{min:00}";
    }
}
