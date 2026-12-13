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

/// <summary>
/// v8.5.1 Native Stardew-style Savings Ledger & Life Progress Menu for Grown Children:
/// - 2-column parchment layout responsive for PC, Gamepad, and Android (Game1.smallFont 1.0f, 0 RenderTarget2D, 0 Game1.ticks).
/// - Header with 64x64 child portrait (strictly Disposed on close), career, stage, romance status, and chosen decor theme.
/// - Left column: Golden Savings card, visual progress bar toward next real goal, home/decor summary (X/14), and contextual action buttons.
/// - Right column: Scrollable live transaction ledger (up to 16 entries) with color-coded income/expense amounts and running balance.
/// </summary>
public sealed class GrownChildLedgerMenu : IClickableMenu
{
    private static readonly Rectangle UpArrowSrc = new(421, 459, 11, 12);
    private static readonly Rectangle DownArrowSrc = new(421, 472, 11, 12);
    private static readonly Rectangle LeftArrowSrc = new(352, 495, 12, 11);
    private static readonly Rectangle RightArrowSrc = new(365, 495, 12, 11);

    private readonly Farmer _owner;
    private readonly List<GrownChildProfile> _switchableProfiles = new();
    private int _currentProfileIndex;
    private GrownChildProfile _profile;
    private Texture2D? _portraitTex;

    private Rectangle _headerRect;
    private Rectangle _portraitFrameRect;
    private Rectangle _prevChildBtn;
    private Rectangle _nextChildBtn;
    private Rectangle _leftColRect;
    private Rectangle _rightColRect;
    private Rectangle _savingsCardRect;
    private Rectangle _goalBarRect;
    private Rectangle _homeCardRect;
    private Rectangle _milestoneBtn;
    private Rectangle _lendBtn;
    private Rectangle _editAppearanceBtn;
    private Rectangle _farmZoneBtn;
    private Rectangle _scrollUpBtn;
    private Rectangle _scrollDownBtn;

    private string _milestoneActionId = string.Empty;
    private string _milestoneBtnLabel = string.Empty;
    private string _zoneBtnMode = string.Empty; // "farm_zone" | "place_coop" | "place_barn"
    private int _scrollOffset;
    private int _visibleRows = 8;
    private bool _actionDispatched;

    public GrownChildLedgerMenu(Farmer owner, GrownChildProfile profile)
    {
        _owner = owner ?? Game1.player;
        _profile = profile;

        var all = GrownChildRegistryService.Instance.GetAllProfiles();
        foreach (var p in all)
        {
            if (p != null && (p.OwnerFarmerId == _owner.UniqueMultiplayerID || !Game1.IsMultiplayer))
                _switchableProfiles.Add(p);
        }
        if (!_switchableProfiles.Any(p => string.Equals(p.ChildNpcId, _profile.ChildNpcId, StringComparison.OrdinalIgnoreCase)))
            _switchableProfiles.Insert(0, _profile);
        _currentProfileIndex = Math.Max(0, _switchableProfiles.FindIndex(p => string.Equals(p.ChildNpcId, _profile.ChildNpcId, StringComparison.OrdinalIgnoreCase)));

        LoadCurrentProfileVisualsAndLayout();
    }

    private void LoadCurrentProfileVisualsAndLayout()
    {
        DisposePortrait();
        _scrollOffset = 0;
        GrownChildHomeDecorService.EnsureThemeAssigned(_profile, persist: false);
        _portraitTex = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(_profile);
        ResolveMilestoneAction();
        RecalculateLayout();
    }

    private void ResolveMilestoneAction()
    {
        _milestoneActionId = string.Empty;
        _milestoneBtnLabel = string.Empty;

        if (GrownChildIndependenceService.CanOfferCottageTalkInHub(_profile, _owner))
        {
            _milestoneActionId = "cottage";
            _milestoneBtnLabel = I18n.Get("grown_child.ledger.btn.talk_cottage");
        }
        else if (GrownChildRanchService.CanOfferRanchBuildInProgressMenu(_profile, _owner, out string ranchKind))
        {
            _milestoneActionId = ranchKind == "Barn" ? "barn" : "coop";
            _milestoneBtnLabel = I18n.Get(ranchKind == "Barn" ? "grown_child.ledger.btn.talk_barn" : "grown_child.ledger.btn.talk_coop");
        }
        else if (GrownChildEconomyService.CanOfferBigCottageInHub(_profile, _owner))
        {
            _milestoneActionId = "big_cottage";
            _milestoneBtnLabel = I18n.Get("grown_child.ledger.btn.talk_big_cottage");
        }
        else if (GrownChildRanchService.CanOfferRanchUpgradeInProgressMenu(_profile, _owner, out string ranchUpgradeKind))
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
        else if (GrownChildMarriageService.CanOfferMarriageTalkInProgressMenu(_profile, _owner))
        {
            _milestoneActionId = "marriage";
            _milestoneBtnLabel = I18n.Get("grown_child.ledger.btn.talk_marriage");
        }
    }

    private void RecalculateLayout()
    {
        int vw = Math.Max(640, Game1.uiViewport.Width);
        int vh = Math.Max(480, Game1.uiViewport.Height);
        width = Math.Min(1040, Math.Max(620, vw - 32));
        height = Math.Min(660, Math.Max(460, vh - 32));
        xPositionOnScreen = Math.Max(8, (vw - width) / 2);
        yPositionOnScreen = Math.Max(8, (vh - height) / 2);

        initializeUpperRightCloseButton();

        int pad = 20;
        int innerW = width - pad * 2;
        int headerH = height < 520 ? 104 : 116;
        _headerRect = new Rectangle(xPositionOnScreen + pad, yPositionOnScreen + 16, innerW, headerH);
        _portraitFrameRect = new Rectangle(_headerRect.X + 12, _headerRect.Y + Math.Max(8, (headerH - 76) / 2), 76, 76);

        if (_switchableProfiles.Count >= 2)
        {
            int arrowY = _headerRect.Y + Math.Max(14, (headerH - 36) / 2);
            _nextChildBtn = new Rectangle(_headerRect.Right - 48, arrowY, 38, 36);
            _prevChildBtn = new Rectangle(_nextChildBtn.X - 44, arrowY, 38, 36);
        }
        else
        {
            _prevChildBtn = Rectangle.Empty;
            _nextChildBtn = Rectangle.Empty;
        }

        int colsY = _headerRect.Bottom + 10;
        int colsH = Math.Max(220, yPositionOnScreen + height - colsY - 16);
        int colGap = 14;
        int leftW = Math.Clamp((int)(innerW * 0.48f), 280, 468);
        int rightW = Math.Max(260, innerW - leftW - colGap);

        _leftColRect = new Rectangle(xPositionOnScreen + pad, colsY, leftW, colsH);
        _rightColRect = new Rectangle(_leftColRect.Right + colGap, colsY, rightW, colsH);

        // Left Column Cards (v8.9.2 spacious 48% column + smart 0.86f..1.0f fit -> 0 text cutoffs on 720p & 1080p!)
        bool isCompact = height < 560;
        bool isUltraCompact = height < 520;
        int lPad = isCompact ? 10 : 14;
        int lx = _leftColRect.X + lPad;
        int lw = _leftColRect.Width - lPad * 2;
        int btnH = isUltraCompact ? 40 : (isCompact ? 44 : 48);
        int btnGap = isCompact ? 6 : 8;
        int savingsH = isUltraCompact ? 110 : (isCompact ? 128 : 146);
        int goalBarGap = isUltraCompact ? 24 : (isCompact ? 30 : 36);
        int goalBarH = isCompact ? 18 : 20;

        int btnY = _leftColRect.Bottom - btnH - (isCompact ? 8 : 10);

        bool isOwnerOrSingleplayer = _profile.OwnerFarmerId == _owner.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer);
        _zoneBtnMode = string.Empty;
        if (isOwnerOrSingleplayer && _profile.IsIndependent)
        {
            if (_profile.IsFarmer)
            {
                _zoneBtnMode = "farm_zone";
            }
            else if (_profile.IsRancher && string.IsNullOrWhiteSpace(_profile.PendingRobinErrandKind))
            {
                var ownedCoop = GrownChildRanchService.FindOwnedCoop(_profile);
                if (ownedCoop == null && !_profile.CoopRequested)
                    _zoneBtnMode = "place_coop";
                else if (ownedCoop != null && ownedCoop.daysOfConstructionLeft.Value <= 0
                    && GrownChildRanchService.FindOwnedBarn(_profile) == null && !_profile.BarnRequested)
                    _zoneBtnMode = "place_barn";
            }
        }

        if (isOwnerOrSingleplayer && !string.IsNullOrEmpty(_zoneBtnMode))
        {
            int halfW = (lw - 6) / 2;
            _editAppearanceBtn = new Rectangle(lx, btnY, halfW, btnH);
            _farmZoneBtn = new Rectangle(lx + halfW + 6, btnY, lw - halfW - 6, btnH);
        }
        else if (isOwnerOrSingleplayer)
        {
            _editAppearanceBtn = new Rectangle(lx, btnY, lw, btnH);
            _farmZoneBtn = Rectangle.Empty;
        }
        else
        {
            _editAppearanceBtn = Rectangle.Empty;
            _farmZoneBtn = Rectangle.Empty;
        }

        bool canShowQuickLend = isOwnerOrSingleplayer
            && _profile.IsIndependent
            && _profile.SavingsGold < GrownChildEconomyService.ParentLoanAmountGold
            && _profile.LoanOwedToParentGold == 0
            && !GrownChildRegistryService.Instance.HasBlockingMilestonePending(_profile);

        int nextBtnY = btnY - btnH - btnGap;
        if (!string.IsNullOrEmpty(_milestoneActionId))
        {
            _milestoneBtn = new Rectangle(lx, nextBtnY, lw, btnH);
            nextBtnY -= (btnH + btnGap);
        }
        else
        {
            _milestoneBtn = Rectangle.Empty;
        }

        if (canShowQuickLend && (height >= 630 || _milestoneBtn == Rectangle.Empty))
        {
            _lendBtn = new Rectangle(lx, nextBtnY, lw, btnH);
        }
        else if (canShowQuickLend && _milestoneBtn != Rectangle.Empty)
        {
            // On < 630px screens with both milestone & lend, split the action row cleanly 50/50 so _homeCardRect never crushes!
            int halfW = (lw - 6) / 2;
            _milestoneBtn = new Rectangle(lx, _milestoneBtn.Y, halfW, btnH);
            _lendBtn = new Rectangle(lx + halfW + 6, _milestoneBtn.Y, lw - halfW - 6, btnH);
        }
        else
        {
            _lendBtn = Rectangle.Empty;
        }

        int buttonsTop = _editAppearanceBtn != Rectangle.Empty ? _editAppearanceBtn.Y : (_leftColRect.Bottom - (isCompact ? 8 : 10));
        if (_milestoneBtn != Rectangle.Empty) buttonsTop = Math.Min(buttonsTop, _milestoneBtn.Y);
        if (_lendBtn != Rectangle.Empty) buttonsTop = Math.Min(buttonsTop, _lendBtn.Y);
        int topMargin = isCompact ? 8 : 10;
        int homeGap = isUltraCompact ? 6 : (isCompact ? 8 : 12);
        int homeBottomMargin = isCompact ? 6 : 8;

        // Guarantee comfortable _homeCardRect without ever overlapping buttons or clipping _savingsCardRect
        int projectedHomeTop = _leftColRect.Y + topMargin + savingsH + goalBarGap + goalBarH + homeGap;
        int availHomeH = buttonsTop - projectedHomeTop - homeBottomMargin;
        if (availHomeH < 72)
        {
            int deficit = 72 - availHomeH;
            int minSavingsH = 88;
            int shrinkSavings = Math.Min(deficit, Math.Max(0, savingsH - minSavingsH));
            savingsH -= shrinkSavings;
            deficit -= shrinkSavings;
            int shrinkGoalGap = Math.Min(deficit, Math.Max(0, goalBarGap - 26));
            goalBarGap -= shrinkGoalGap;
        }

        _savingsCardRect = new Rectangle(lx, _leftColRect.Y + topMargin, lw, savingsH);
        _goalBarRect = new Rectangle(lx + 10, _savingsCardRect.Bottom + goalBarGap, lw - 20, goalBarH);

        int homeTop = _goalBarRect.Bottom + homeGap;
        int homeH = Math.Max(48, buttonsTop - homeTop - homeBottomMargin);
        _homeCardRect = new Rectangle(lx, homeTop, lw, homeH);

        // Right Column Scroll controls (leave room for header + summary bar)
        int listH = Math.Max(156, _rightColRect.Height - 78);
        _visibleRows = Math.Clamp(listH / 42, 4, 9);
        _scrollUpBtn = new Rectangle(_rightColRect.Right - 44, _rightColRect.Y + 10, 34, 34);
        _scrollDownBtn = new Rectangle(_rightColRect.Right - 44, _rightColRect.Bottom - 44, 34, 34);

        BuildGamepadComponents();
    }

    private void BuildGamepadComponents()
    {
        string? prevSnapName = currentlySnappedComponent?.name;
        allClickableComponents = new List<ClickableComponent>();
        int cid = 6200;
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
        AddComp(_nextChildBtn, "nextChild");
        AddComp(_lendBtn, "lend1000");
        AddComp(_milestoneBtn, "milestone");
        AddComp(_editAppearanceBtn, "editAppearance");
        AddComp(_farmZoneBtn, "farmZone");
        AddComp(_scrollUpBtn, "scrollUp");
        AddComp(_scrollDownBtn, "scrollDown");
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

    private void DisposePortrait()
    {
        try
        {
            _portraitTex?.Dispose();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ledger] Portrait texture dispose failed: {ex.Message}", LogLevel.Trace);
        }
        _portraitTex = null;
    }

    protected override void cleanupBeforeExit()
    {
        DisposePortrait();
        base.cleanupBeforeExit();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void emergencyShutDown()
    {
        DisposePortrait();
        base.emergencyShutDown();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        RecalculateLayout();
    }

    public override void receiveScrollWheelAction(int direction)
    {
        int total = _profile.RecentLedger?.Count ?? 0;
        int maxScroll = Math.Max(0, total - _visibleRows);
        if (maxScroll <= 0) return;

        int next = Math.Clamp(_scrollOffset + (direction > 0 ? -1 : 1), 0, maxScroll);
        if (next != _scrollOffset)
        {
            _scrollOffset = next;
            Game1.playSound("shiny4");
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape || key == Keys.E)
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.B)
        {
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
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

        int total = _profile.RecentLedger?.Count ?? 0;
        int maxScroll = Math.Max(0, total - _visibleRows);
        if (maxScroll > 0)
        {
            if (_scrollUpBtn.Contains(x, y) && _scrollOffset > 0)
            {
                _scrollOffset--;
                Game1.playSound("shwip");
                return;
            }
            if (_scrollDownBtn.Contains(x, y) && _scrollOffset < maxScroll)
            {
                _scrollOffset++;
                Game1.playSound("shwip");
                return;
            }
        }

        if (_switchableProfiles.Count >= 2)
        {
            if (_prevChildBtn.Contains(x, y))
            {
                _currentProfileIndex = (_currentProfileIndex - 1 + _switchableProfiles.Count) % _switchableProfiles.Count;
                _profile = _switchableProfiles[_currentProfileIndex];
                Game1.playSound("shwip");
                LoadCurrentProfileVisualsAndLayout();
                return;
            }
            if (_nextChildBtn.Contains(x, y))
            {
                _currentProfileIndex = (_currentProfileIndex + 1) % _switchableProfiles.Count;
                _profile = _switchableProfiles[_currentProfileIndex];
                Game1.playSound("shwip");
                LoadCurrentProfileVisualsAndLayout();
                return;
            }
        }

        if (_actionDispatched)
            return;

        if (_lendBtn != Rectangle.Empty && _lendBtn.Contains(x, y))
        {
            _actionDispatched = true;
            Game1.playSound("smallSelect");
            string cid = _profile.ChildNpcId;
            long uid = _owner.UniqueMultiplayerID;
            // Close Ledger BEFORE drawing child's reply DialogueBox so exitThisMenuNoSound() never wipes it!
            exitThisMenuNoSound();
            GrownChildMenuLauncher.Enqueue(
                tag: $"LedgerLoan:{cid}",
                owner: _owner,
                openAction: () =>
                {
                    GrownChildEconomyService.Instance.ApplyParentLoanDecision(cid, "approve_parent_loan_1000", uid, showFeedbackToLocalPlayer: true);
                },
                fromQuestionDialogue: false);
            return;
        }

        if (_farmZoneBtn != Rectangle.Empty && _farmZoneBtn.Contains(x, y))
        {
            if (GrownChildTerritoryHelper.ResolveTerritoryLocation(_profile) == null)
                return;
            _actionDispatched = true;
            Game1.playSound("smallSelect");
            var ownerRef = _owner;
            string cid = _profile.ChildNpcId;
            string mode = _zoneBtnMode;
            exitThisMenuNoSound();
            GrownChildMenuLauncher.Enqueue(
                tag: $"LedgerZoneOrRanch:{cid}:{mode}",
                owner: ownerRef,
                openAction: () =>
                {
                    if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null)
                        return;
                    if (GrownChildTerritoryHelper.ResolveTerritoryLocation(liveProf) == null)
                        return;
                    if (mode == "place_coop")
                        Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(ownerRef, liveProf, "Coop");
                    else if (mode == "place_barn")
                        Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(ownerRef, liveProf, "Barn");
                    else
                        Game1.activeClickableMenu = new GrownChildFarmZoneMenu(ownerRef, liveProf);
                },
                fromQuestionDialogue: false);
            return;
        }

        if (_editAppearanceBtn != Rectangle.Empty && _editAppearanceBtn.Contains(x, y))
        {
            _actionDispatched = true;
            Game1.playSound("smallSelect");
            var ownerRef = _owner;
            string cid = _profile.ChildNpcId;
            exitThisMenuNoSound();
            GrownChildMenuLauncher.Enqueue(
                tag: $"LedgerEditAppearance:{cid}",
                owner: ownerRef,
                openAction: () =>
                {
                    if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) || liveProf == null)
                        return;
                    Game1.activeClickableMenu = GrownChildCreatorMenu.CreateForEditing(
                        ownerRef,
                        liveProf,
                        updated =>
                        {
                            if (Context.IsMainPlayer)
                                GrownChildRegistryService.Instance.UpdatePromotedChild(updated, out _);
                            else
                                ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(updated, isNewPromotion: false, slotIndex: updated.SlotIndex, sourceChildName: updated.SourceChildName);
                        });
                },
                fromQuestionDialogue: false);
            return;
        }

        if (_milestoneBtn != Rectangle.Empty && _milestoneBtn.Contains(x, y))
        {
            _actionDispatched = true;
            Game1.playSound("smallSelect");
            string act = _milestoneActionId;
            string cid = _profile.ChildNpcId;
            var ownerRef = _owner;
            exitThisMenuNoSound();
            GrownChildMenuLauncher.Enqueue(
                tag: $"LedgerMilestone:{cid}:{act}",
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
                },
                fromQuestionDialogue: false);
        }
    }

    public override void draw(SpriteBatch b)
    {
        int mx = Game1.getMouseX(true);
        int my = Game1.getMouseY(true);

        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.65f);

        // Main parchment frame
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, width, height, Color.White);

        DrawHeader(b);
        DrawLeftColumn(b, mx, my);
        DrawRightColumn(b, mx, my);

        upperRightCloseButton?.draw(b);
        drawMouse(b);
    }

    private void DrawHeader(SpriteBatch b)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _headerRect.X, _headerRect.Y, _headerRect.Width, _headerRect.Height,
            new Color(248, 234, 204), 1f, drawShadow: false);

        // Portrait frame + 64x64 portrait
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _portraitFrameRect.X, _portraitFrameRect.Y, _portraitFrameRect.Width, _portraitFrameRect.Height,
            Color.White, 1f, drawShadow: false);
        if (_portraitTex != null && !_portraitTex.IsDisposed)
        {
            Rectangle src = _portraitTex.Width >= 128 ? new Rectangle(64, 0, 64, 64) : new Rectangle(0, 0, 64, 64);
            Rectangle dst = new(_portraitFrameRect.X + 6, _portraitFrameRect.Y + 6, 64, 64);
            b.Draw(_portraitTex, dst, src, Color.White);
        }

        int tx = _portraitFrameRect.Right + 14;
        float rightReserve = _switchableProfiles.Count >= 2 ? 104f : 48f;
        float maxTextW = Math.Max(180f, _headerRect.Right - tx - rightReserve);

        int stage = Math.Clamp(_profile.GrowthStage, 1, 4);
        string career = I18n.Get(GrownChildCareerRegistry.Resolve(_profile).DisplayNameI18nKey);
        string title = I18n.Get("grown_child.ledger.title", new { childName = _profile.DisplayName });
        bool tightHeader = _headerRect.Height < 112;
        DrawFittedText(b, title, Game1.dialogueFont, new Vector2(tx, _headerRect.Y + (tightHeader ? 8 : 10)), maxTextW, new Color(76, 38, 16), 0.86f);

        string romStatus = ResolveRomanceStatusText();
        string themeName = GrownChildHomeDecorService.GetLocalizedThemeName(_profile.DecorThemeId);
        string sub1 = I18n.Get("grown_child.ledger.header_meta", new
        {
            career,
            stage = stage.ToString(),
            romance = romStatus
        });
        string sub2 = I18n.Get("grown_child.ledger.header_style", new { theme = themeName });

        DrawFittedText(b, sub1, Game1.smallFont, new Vector2(tx, _headerRect.Y + (tightHeader ? 44 : 48)), maxTextW, Game1.textColor, 0.86f);
        DrawFittedText(b, sub2, Game1.smallFont, new Vector2(tx, _headerRect.Y + (tightHeader ? 70 : 78)), maxTextW, new Color(96, 64, 34), 0.86f);

        if (_switchableProfiles.Count >= 2)
        {
            int mx = Game1.getMouseX(true);
            int my = Game1.getMouseY(true);
            DrawScrollArrow(b, _prevChildBtn, LeftArrowSrc, mx, my);
            DrawScrollArrow(b, _nextChildBtn, RightArrowSrc, mx, my);
        }
    }

    private void DrawLeftColumn(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _leftColRect.X, _leftColRect.Y, _leftColRect.Width, _leftColRect.Height,
            new Color(246, 232, 206), 1f, drawShadow: false);

        // Golden Savings Card
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _savingsCardRect.X, _savingsCardRect.Y, _savingsCardRect.Width, _savingsCardRect.Height,
            new Color(255, 240, 186), 1f, drawShadow: false);

        float cardTextW = Math.Max(140f, _savingsCardRect.Width - 28f);
        bool tightSavings = _savingsCardRect.Height < 116;
        DrawFittedText(b, I18n.Get("grown_child.ledger.savings_label"), Game1.smallFont,
            new Vector2(_savingsCardRect.X + 14, _savingsCardRect.Y + (tightSavings ? 6 : 10)), cardTextW, new Color(102, 58, 18), 0.88f);

        string goldBig = $"{_profile.SavingsGold:N0}g";
        GrownChildUiText.Draw(b, goldBig, Game1.dialogueFont,
            new Vector2(_savingsCardRect.X + 14, _savingsCardRect.Y + (tightSavings ? 26 : 34)), new Color(68, 92, 24), tightSavings ? 0.80f : 1.0f);

        string earnedSpentLine = I18n.Get("grown_child.ledger.earned_spent", new
        {
            earned = _profile.TotalGoldEarned.ToString("N0"),
            spent = _profile.TotalGoldSpent.ToString("N0")
        });

        if (_profile.LoanOwedToParentGold > 0 && _savingsCardRect.Height >= 142)
        {
            DrawFittedText(b, earnedSpentLine, Game1.smallFont,
                new Vector2(_savingsCardRect.X + 14, _savingsCardRect.Y + 76), cardTextW, new Color(88, 56, 28), 0.86f);
            string loanLine = I18n.Get("grown_child.ledger.loan_owed_line", new { owed = _profile.LoanOwedToParentGold.ToString("N0") });
            DrawFittedText(b, loanLine, Game1.smallFont,
                new Vector2(_savingsCardRect.X + 14, _savingsCardRect.Bottom - 34), cardTextW, new Color(148, 56, 26), 0.86f);
        }
        else
        {
            string totalsLine = _profile.LoanOwedToParentGold > 0
                ? I18n.Get("grown_child.ledger.loan_owed_line", new { owed = _profile.LoanOwedToParentGold.ToString("N0") })
                : earnedSpentLine;
            Color totalsColor = _profile.LoanOwedToParentGold > 0 ? new Color(148, 56, 26) : new Color(88, 56, 28);
            DrawFittedText(b, totalsLine, Game1.smallFont,
                new Vector2(_savingsCardRect.X + 14, _savingsCardRect.Bottom - (tightSavings ? 32 : 36)), cardTextW, totalsColor, 0.86f);
        }

        // Visual Progress Bar toward next real goal (readable full text via 0.86f..1.0f fit, never touches _savingsCardRect.Bottom!)
        ResolveNextGoal(out string goalLabel, out int currentVal, out int targetVal, out bool allDone);
        int goalLblY = Math.Max(_savingsCardRect.Bottom + 2, _goalBarRect.Y - 25);
        DrawFittedText(b, goalLabel, Game1.smallFont,
            new Vector2(_goalBarRect.X, goalLblY), _goalBarRect.Width, Game1.textColor, 0.86f);

        b.Draw(Game1.staminaRect, new Rectangle(_goalBarRect.X - 2, _goalBarRect.Y - 2, _goalBarRect.Width + 4, _goalBarRect.Height + 4), new Color(92, 58, 28));
        b.Draw(Game1.staminaRect, _goalBarRect, new Color(224, 206, 174));
        float pct = targetVal > 0 ? Math.Clamp((float)currentVal / targetVal, 0f, 1f) : 1f;
        int fillW = (int)Math.Round(_goalBarRect.Width * pct);
        if (fillW > 0)
        {
            Color fillCol = allDone ? new Color(218, 168, 42) : new Color(86, 168, 72);
            b.Draw(Game1.staminaRect, new Rectangle(_goalBarRect.X, _goalBarRect.Y, fillW, _goalBarRect.Height), fillCol);
        }

        // Home & Decor Summary Card
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _homeCardRect.X, _homeCardRect.Y, _homeCardRect.Width, _homeCardRect.Height,
            new Color(252, 244, 224), 1f, drawShadow: false);

        int hx = _homeCardRect.X + 14;
        int lineStep = Math.Clamp((_homeCardRect.Height - 14) / 3, 18, 26);
        int hy = _homeCardRect.Y + (_homeCardRect.Height < 84 ? 5 : 10);
        float hw = Math.Max(140f, _homeCardRect.Width - 28f);

        string cottageKey = _profile.BigCottageUpgraded
            ? "grown_child.progress.cottage_big"
            : (_profile.BigCottageUpgradeRequested
                ? "grown_child.progress.cottage_upgrading"
                : (_profile.IsIndependent ? "grown_child.progress.cottage_starter" : "grown_child.progress.cottage_home"));
        string homeLine1 = I18n.Get("grown_child.ledger.home_status", new { status = I18n.Get(cottageKey) });
        DrawFittedText(b, homeLine1, Game1.smallFont, new Vector2(hx, hy), hw, Game1.textColor, 0.86f);

        string workLine;
        if (_profile.IsRancher)
        {
            int animals = GrownChildRanchService.GetOwnedAnimals(_profile).Count;
            GrownChildRanchService.TryResolveOwnedRanchBuilding(_profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false);
            GrownChildRanchService.TryResolveOwnedRanchBuilding(_profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: false);
            int coopLv = coop != null ? GrownChildRanchService.GetBuildingTier(coop, isBarn: false) : 0;
            int barnLv = barn != null ? GrownChildRanchService.GetBuildingTier(barn, isBarn: true) : 0;
            workLine = I18n.Get("grown_child.ledger.work_rancher_tiers", new
            {
                coopLv = coopLv.ToString(),
                barnLv = barnLv.ToString(),
                animals = animals.ToString(),
                sold = _profile.TotalAnimalProductsSold.ToString()
            });
            GameLocation? remoteRanchLoc = (coopLoc != null && !GrownChildRanchService.IsBuildingInCurrentTerritory(_profile, coopLoc))
                ? coopLoc
                : ((barnLoc != null && !GrownChildRanchService.IsBuildingInCurrentTerritory(_profile, barnLoc)) ? barnLoc : null);
            if (remoteRanchLoc != null)
            {
                string remoteLabel = GrownChildFamilyStatusService.LocalizeLocationName(remoteRanchLoc.NameOrUniqueName, _profile);
                workLine = $"{workLine} ({remoteLabel})";
            }
        }
        else if (_profile.IsFisher)
        {
            workLine = I18n.Get("grown_child.ledger.work_fisher", new
            {
                rod = GrownChildFisherService.GetLocalizedRodName(_profile.FishingRodTier),
                caught = _profile.TotalFishCaught.ToString(),
                basket = (_profile.FishBasketIds?.Count ?? 0).ToString()
            });
        }
        else
        {
            int maxTiles = GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(_profile);
            workLine = I18n.Get("grown_child.ledger.work_farmer", new
            {
                tiles = maxTiles.ToString(),
                seeds = _profile.GetSeasonalSeedsCount(Game1.currentSeason).ToString(),
                harvests = _profile.TotalCropsHarvested.ToString()
            });
        }
        DrawFittedText(b, workLine, Game1.smallFont, new Vector2(hx, hy + lineStep), hw, Game1.textColor, 0.86f);

        int decorDone = _profile.InstalledDecorStepIds?.Count ?? 0;
        string decorLine = I18n.Get("grown_child.ledger.decor_progress", new
        {
            done = decorDone.ToString(),
            total = GrownChildHomeDecorService.TotalDecorSteps.ToString()
        });
        DrawFittedText(b, decorLine, Game1.smallFont, new Vector2(hx, hy + lineStep * 2), hw, new Color(78, 52, 26), 0.86f);

        // Quick-action buttons
        if (_lendBtn != Rectangle.Empty)
        {
            DrawNativeButton(b, _lendBtn, I18n.Get("grown_child.ledger.btn.lend_1000"), new Color(214, 240, 255), true, mx, my);
        }
        if (_milestoneBtn != Rectangle.Empty)
        {
            DrawNativeButton(b, _milestoneBtn, _milestoneBtnLabel, new Color(255, 224, 152), true, mx, my);
        }
        if (_editAppearanceBtn != Rectangle.Empty)
        {
            DrawNativeButton(b, _editAppearanceBtn, I18n.Get("grown_child.ledger.btn.edit_appearance"), new Color(224, 240, 210), false, mx, my);
        }
        if (_farmZoneBtn != Rectangle.Empty)
        {
            string zoneBtnKey = _zoneBtnMode switch
            {
                "place_coop" => "grown_child.ranch_place.btn_pick_coop",
                "place_barn" => "grown_child.ranch_place.btn_pick_barn",
                _ => "grown_child.farm_zone.btn_pick"
            };
            DrawNativeButton(b, _farmZoneBtn, I18n.Get(zoneBtnKey), new Color(204, 238, 194), false, mx, my);
        }
    }

    private void DrawRightColumn(SpriteBatch b, int mx, int my)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _rightColRect.X, _rightColRect.Y, _rightColRect.Width, _rightColRect.Height,
            new Color(250, 240, 218), 1f, drawShadow: false);

        int rx = _rightColRect.X + 16;
        int ry = _rightColRect.Y + 10;
        float rw = Math.Max(180f, _rightColRect.Width - 64f);

        DrawTruncatedText(b, I18n.Get("grown_child.ledger.history_title"), Game1.smallFont,
            new Vector2(rx, ry), rw, new Color(76, 38, 16));

        string loanText = _profile.LoanOwedToParentGold > 0
            ? $"{_profile.LoanOwedToParentGold:N0}g"
            : I18n.Get("grown_child.qol.savings.loan_none");
        string summaryBar = I18n.Get("grown_child.qol.savings.summary_bar", new
        {
            savings = _profile.SavingsGold.ToString("N0"),
            earned = _profile.TotalGoldEarned.ToString("N0"),
            loan = loanText
        });
        DrawFittedText(b, summaryBar, Game1.smallFont, new Vector2(rx, ry + 26), rw, new Color(86, 58, 30), 0.78f);

        // Subtle divider line
        int listTop = ry + 56;
        b.Draw(Game1.staminaRect, new Rectangle(rx, listTop - 6, _rightColRect.Width - 32, 2), new Color(176, 140, 96));

        var entries = _profile.RecentLedger;
        if (entries == null || entries.Count == 0)
        {
            string emptyMsg = Game1.parseText(I18n.Get("grown_child.ledger.empty"), Game1.smallFont, _rightColRect.Width - 40);
            GrownChildUiText.Draw(b, emptyMsg, Game1.smallFont, new Vector2(rx, listTop + 18), new Color(108, 78, 48));
            return;
        }

        int maxScroll = Math.Max(0, entries.Count - _visibleRows);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, maxScroll);

        int rowH = 42;
        int rowW = _rightColRect.Width - (maxScroll > 0 ? 60 : 32);

        for (int i = 0; i < _visibleRows && (_scrollOffset + i) < entries.Count; i++)
        {
            var e = entries[_scrollOffset + i];
            int y = listTop + i * rowH;

            if (i % 2 == 0)
            {
                b.Draw(Game1.staminaRect, new Rectangle(rx - 4, y - 2, rowW + 8, rowH - 4), new Color(236, 220, 188) * 0.65f);
            }

            string seasonShort = GetShortSeasonLabel(e.Season);
            string dateStr = $"{seasonShort} {e.Day}";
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

            // Date column (92px wide so 2-digit dates like "Ver 10", "Pri 28", "Inv 15" NEVER truncate!)
            DrawTruncatedText(b, dateStr, Game1.smallFont, new Vector2(rx, y + 6), 92f, new Color(106, 74, 42));

            // Amount + balance strictly right-aligned with 10px gap
            Vector2 amtSz = Game1.smallFont.MeasureString(amountStr);
            Vector2 balSz = Game1.smallFont.MeasureString(balStr);
            float balX = (float)Math.Round(rx + rowW - balSz.X);
            float amtX = (float)Math.Round(balX - amtSz.X - 10f);

            // Detail column strictly bounded with 12px safety margin before amount (0 collision guaranteed!)
            float detailX = rx + 96f;
            float detailMaxW = Math.Max(48f, amtX - detailX - 12f);
            DrawTruncatedText(b, detail, Game1.smallFont, new Vector2(detailX, y + 6), detailMaxW, Game1.textColor);

            GrownChildUiText.Draw(b, amountStr, Game1.smallFont, new Vector2(amtX, y + 6), amtColor);
            GrownChildUiText.Draw(b, balStr, Game1.smallFont, new Vector2(balX, y + 6), new Color(110, 82, 52), 1.0f);
        }

        // Scroll arrows if > visibleRows
        if (maxScroll > 0)
        {
            if (_scrollOffset > 0)
                DrawScrollArrow(b, _scrollUpBtn, UpArrowSrc, mx, my);
            if (_scrollOffset < maxScroll)
                DrawScrollArrow(b, _scrollDownBtn, DownArrowSrc, mx, my);
        }
    }

    private void ResolveNextGoal(out string label, out int current, out int target, out bool allDone)
    {
        allDone = false;
        current = _profile.SavingsGold;

        if (!_profile.IsIndependent)
        {
            int daysGrown = Math.Max(0, Game1.Date.TotalDays - _profile.GrownOnTotalDay);
            int reqDays = GrownChildIndependenceService.GetConfiguredDaysBeforeIndependence();
            current = Math.Min(daysGrown, reqDays);
            target = Math.Max(1, reqDays);
            label = I18n.Get("grown_child.ledger.goal_cottage_days", new
            {
                current = current.ToString(),
                target = target.ToString()
            });
            return;
        }

        if (_profile.IsRancher && string.IsNullOrWhiteSpace(_profile.AssignedCoopIndoorsName))
        {
            target = GrownChildRanchService.CoopCostGold;
            label = I18n.Get("grown_child.ledger.goal_coop", new
            {
                current = Math.Min(current, target).ToString("N0"),
                target = target.ToString("N0")
            });
            return;
        }

        if (_profile.IsRancher && string.IsNullOrWhiteSpace(_profile.AssignedBarnIndoorsName))
        {
            target = GrownChildRanchService.BarnCostGold;
            label = I18n.Get("grown_child.ledger.goal_barn", new
            {
                current = Math.Min(current, target).ToString("N0"),
                target = target.ToString("N0")
            });
            return;
        }

        if (!_profile.BigCottageUpgraded && _profile.Territory?.UsesExistingHouse != true)
        {
            target = GrownChildEconomyService.GetConfiguredBigCottageGoal();
            label = I18n.Get("grown_child.ledger.goal_big_cottage", new
            {
                current = Math.Min(current, target).ToString("N0"),
                target = target.ToString("N0")
            });
            return;
        }

        if (_profile.IsRancher && GrownChildRanchService.TryGetNextRanchUpgrade(_profile, out string nextUpgKind, out _, out int upgCost, out _))
        {
            target = upgCost;
            string goalKey = nextUpgKind switch
            {
                "BigCoop" => "grown_child.ledger.goal_big_coop",
                "DeluxeCoop" => "grown_child.ledger.goal_deluxe_coop",
                "BigBarn" => "grown_child.ledger.goal_big_barn",
                _ => "grown_child.ledger.goal_deluxe_barn"
            };
            label = I18n.Get(goalKey, new
            {
                current = Math.Min(current, target).ToString("N0"),
                target = target.ToString("N0")
            });
            return;
        }

        int decorDone = _profile.InstalledDecorStepIds?.Count ?? 0;
        if (_profile.Territory?.UsesExistingHouse != true && decorDone < GrownChildHomeDecorService.TotalDecorSteps)
        {
            current = decorDone;
            target = GrownChildHomeDecorService.TotalDecorSteps;
            label = I18n.Get("grown_child.ledger.goal_decor", new
            {
                current = decorDone.ToString(),
                target = target.ToString()
            });
            return;
        }

        allDone = true;
        current = 1;
        target = 1;
        label = I18n.Get("grown_child.ledger.goal_all_done");
    }

    private string ResolveRomanceStatusText()
    {
        if (string.IsNullOrWhiteSpace(_profile.PartnerNpcId) || _profile.CourtshipStage <= 0)
            return I18n.Get("grown_child.ledger.romance.single");

        var pNpc = Game1.getCharacterFromName(_profile.PartnerNpcId, mustBeVillager: false);
        string partnerName = pNpc?.displayName ?? _profile.PartnerNpcId;

        return _profile.CourtshipStage switch
        {
            1 => I18n.Get("grown_child.ledger.romance.courting_secret"),
            2 => I18n.Get("grown_child.ledger.romance.courting", new { partnerName }),
            3 => I18n.Get("grown_child.ledger.romance.engaged", new { partnerName }),
            _ => I18n.Get("grown_child.ledger.romance.married", new { partnerName })
        };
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

    // v9.0.0 Crisp typography: bitmap fonts at exactly 1.0 on PC / Deck (0.90 safety floor only below 640 px);
    // overflowing text is truncated cleanly with "..." (cached by text + width) and snapped to whole pixels.
    private static float CrispFloor => Game1.uiViewport.Width < 640 ? 0.90f : 1.0f;

    private static Vector2 Px(Vector2 v) => new((float)Math.Round(v.X), (float)Math.Round(v.Y));

    private static readonly Dictionary<(string Text, int Width, SpriteFont Font), string> _truncateCache = new();

    internal static void ClearStaticTextCaches() => _truncateCache.Clear();

    private static string TruncateToWidth(string text, SpriteFont font, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f)
            return string.Empty;
        if (font.MeasureString(text).X <= maxWidth)
            return text;
        var key = (text, (int)maxWidth, font);
        if (_truncateCache.TryGetValue(key, out string? cached))
            return cached;

        const string ellipsis = "...";
        string result;
        float ellW = font.MeasureString(ellipsis).X;
        if (ellW >= maxWidth)
        {
            result = ellipsis;
        }
        else
        {
            int lo = 0;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                string sub = text.Substring(0, mid).TrimEnd();
                if (font.MeasureString(sub).X + ellW <= maxWidth)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            result = lo > 0 ? text.Substring(0, lo).TrimEnd() + ellipsis : ellipsis;
        }

        if (_truncateCache.Count >= 512)
            _truncateCache.Clear();
        _truncateCache[key] = result;
        return result;
    }

    private static void DrawFittedText(SpriteBatch b, string text, SpriteFont font, Vector2 pos, float maxWidth, Color color, float minScale = 1.0f)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f) return;
        Vector2 at = Px(pos);
        float rawW = font.MeasureString(text).X;
        if (rawW <= maxWidth)
        {
            GrownChildUiText.Draw(b, text, font, at, color, 1.0f);
            return;
        }

        float scale = Math.Clamp(maxWidth / rawW, Math.Clamp(minScale, CrispFloor, 1.0f), 1.0f);
        string fitted = rawW * scale > maxWidth
            ? TruncateToWidth(text, font, maxWidth / scale)
            : text;
        GrownChildUiText.Draw(b, fitted, font, at, color, scale);
    }

    private static void DrawTruncatedText(SpriteBatch b, string text, SpriteFont font, Vector2 pos, float maxWidth, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        string fitted = TruncateToWidth(text, font, maxWidth);
        GrownChildUiText.Draw(b, fitted, font, Px(pos), color, 1.0f);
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

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool bold, int mx, int my)
    {
        bool hovered = rect.Contains(mx, my);
        Color boxTint = hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint;
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);
        float maxW = Math.Max(24f, rect.Width - 22f);
        float rawW = Game1.smallFont.MeasureString(label).X;
        float scale = rawW > maxW ? Math.Clamp(maxW / rawW, CrispFloor, 1.0f) : 1.0f;
        string fitted = rawW * scale > maxW ? TruncateToWidth(label, Game1.smallFont, maxW / scale) : label;
        Vector2 sz = Game1.smallFont.MeasureString(fitted) * scale;
        Vector2 pos = Px(new Vector2(rect.X + (rect.Width - sz.X) / 2f, rect.Y + (rect.Height - sz.Y) / 2f + 1f));
        GrownChildUiText.Draw(b, fitted, Game1.smallFont, pos, bold ? new Color(72, 34, 14) : Game1.textColor, scale);
    }
}
