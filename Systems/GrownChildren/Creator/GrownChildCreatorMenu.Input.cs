using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildCreatorMenu : IClickableMenu
{
    public override void receiveKeyPress(Keys key)
    {
        if (_nameBox.Selected || _parentTitleBox.Selected || (_spouseTitleBox?.Selected == true))
        {
            if (key == Keys.Escape || key == Keys.Enter)
            {
                ReleaseTextBoxes();
                SyncTextBoxesToDraft();
            }
            return;
        }

        if (key == Keys.Escape)
        {
            ReleaseTextBoxes();
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }
        if (key == Keys.Left || key == Keys.Right)
        {
            if (TryNudgeSnappedHsbPicker(key == Keys.Right ? 0.04f : -0.04f))
                return;
        }
        base.receiveKeyPress(key);
    }

    public override void applyMovementKey(int direction)
    {
        // Intercept Gamepad/SnappyMenus Left(3)/Right(1) when snapped on an HSB slider so cursor stays on the bar!
        if ((direction == 1 || direction == 3)
            && TryNudgeSnappedHsbPicker(direction == 1 ? 0.04f : -0.04f))
        {
            return;
        }
        base.applyMovementKey(direction);
    }

    private bool TryNudgeSnappedHsbPicker(float delta)
    {
        string? name = currentlySnappedComponent?.name;
        if (string.IsNullOrEmpty(name) || !name.StartsWith("hsb_", StringComparison.Ordinal))
            return false;

        int lastUnderscore = name.LastIndexOf('_');
        if (lastUnderscore <= 4 || !int.TryParse(name.Substring(lastUnderscore + 1), out int channel))
            return false;

        string key = name.Substring(4, lastUnderscore - 4);
        var list = _activeTab == 0 ? _identityColorPickers : (_activeTab == 1 ? _clothingColorPickers : null);
        var widget = list?.FirstOrDefault(w => string.Equals(w.Key, key, StringComparison.Ordinal));
        if (widget == null)
            return false;

        widget.NudgeChannel(channel, delta);
        SetColorHexForKey(widget.Key, GrownChildAppearance.ToHexColor(widget.GetColor()));
        Game1.playSound("shiny4");
        RefreshSpriteAndPortraitPreview();
        return true;
    }

    public override void leftClickHeld(int x, int y)
    {
        base.leftClickHeld(x, y);
        if (_activeDragPicker != null && _activeDragChannel >= 0)
        {
            if (_activeDragPicker.ApplyChannelX(_activeDragChannel, x))
            {
                string newHex = GrownChildAppearance.ToHexColor(_activeDragPicker.GetColor());
                if (!string.Equals(GetColorHexForKey(_activeDragPicker.Key), newHex, StringComparison.OrdinalIgnoreCase))
                {
                    SetColorHexForKey(_activeDragPicker.Key, newHex);
                    _previewRebuildPending = true;
                }
            }
        }
    }

    public override void releaseLeftClick(int x, int y)
    {
        base.releaseLeftClick(x, y);
        if (_activeDragPicker != null)
        {
            _activeDragPicker = null;
            _activeDragChannel = -1;
            if (_previewRebuildPending)
            {
                _previewRebuildPending = false;
                _previewRebuildCooldownMs = 0.0;
                RefreshSpriteAndPortraitPreview();
            }
        }
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
        {
            ReleaseTextBoxes();
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }

        // Update text box focus strictly on explicit click (with SelectMe() for Android/Gamepad virtual keyboard)
        if (_activeTab == 0)
        {
            bool hitName = new Rectangle(_nameBox.X, _nameBox.Y, _nameBox.Width, _nameBox.Height).Contains(x, y);
            bool hitParent = new Rectangle(_parentTitleBox.X, _parentTitleBox.Y, _parentTitleBox.Width, _parentTitleBox.Height).Contains(x, y);
            bool hitSpouse = _hasSpouse && _spouseTitleBox != null
                && new Rectangle(_spouseTitleBox.X, _spouseTitleBox.Y, _spouseTitleBox.Width, _spouseTitleBox.Height).Contains(x, y);
            if (hitName)
            {
                _parentTitleBox.Selected = false;
                if (_spouseTitleBox != null) _spouseTitleBox.Selected = false;
                _nameBox.SelectMe();
                Game1.playSound("smallSelect");
                return;
            }
            if (hitParent)
            {
                _nameBox.Selected = false;
                if (_spouseTitleBox != null) _spouseTitleBox.Selected = false;
                _parentTitleBox.SelectMe();
                Game1.playSound("smallSelect");
                return;
            }
            if (hitSpouse && _spouseTitleBox != null)
            {
                _nameBox.Selected = false;
                _parentTitleBox.Selected = false;
                _spouseTitleBox.SelectMe();
                Game1.playSound("smallSelect");
                return;
            }
            ReleaseTextBoxes();
        }
        else
        {
            ReleaseTextBoxes();
        }

        SyncTextBoxesToDraft();

        // Left stage controls
        if (_rotLeftBtn.Contains(x, y))
        {
            _previewRow = (_previewRow + 3) % 4;
            Game1.playSound("shwip");
            return;
        }
        if (_rotRightBtn.Contains(x, y))
        {
            _previewRow = (_previewRow + 1) % 4;
            Game1.playSound("shwip");
            return;
        }
        if (_walkToggleBtn.Contains(x, y))
        {
            _isWalkingPreview = !_isWalkingPreview;
            Game1.playSound("smallSelect");
            return;
        }
        if (_randomBtn.Contains(x, y))
        {
            RandomizeLook();
            Game1.playSound("drumkit6");
            RefreshSpriteAndPortraitPreview();
            return;
        }
        if (_selectPortraitBtn.Contains(x, y) || _portraitThumbRect.Contains(x, y))
        {
            OpenPortraitPicker();
            return;
        }
        if (_careerBadgeBtn != Rectangle.Empty && _careerBadgeBtn.Contains(x, y))
        {
            _draft.CareerPath = GrownChildCareerRegistry.GetNextCareerId(_draft.CareerPath);
            Game1.playSound("shwip");
            return;
        }

        // 3 Tabs
        if (_tabIdentityBtn.Contains(x, y))
        {
            SwitchTab(0);
            return;
        }
        if (_tabClothingBtn.Contains(x, y))
        {
            SwitchTab(1);
            return;
        }
        if (_tabPersonalityBtn.Contains(x, y))
        {
            SwitchTab(2);
            return;
        }

        // Bottom actions
        if (_cancelBtn != Rectangle.Empty && _cancelBtn.Contains(x, y))
        {
            _activeDragPicker = null;
            _activeDragChannel = -1;
            ReleaseTextBoxes();
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }
        if (_confirmBtn.Contains(x, y))
        {
            if (_confirmedInvoked)
                return;
            _confirmedInvoked = true;
            _activeDragPicker = null;
            _activeDragChannel = -1;
            ReleaseTextBoxes();

            if (_mode == CreatorMode.QaPreview)
            {
                Game1.playSound("bigDeSelect");
                exitThisMenuNoSound();
                return;
            }

            SyncTextBoxesToDraft();
            if (string.IsNullOrWhiteSpace(_draft.DisplayName))
                _draft.DisplayName = I18n.Get("grown_child.creator.default_name");

            Game1.playSound("coin");
            var confirmed = _draft.Clone();
            exitThisMenuNoSound();
            _onConfirmed?.Invoke(confirmed);
            return;
        }

        if (_activeTab == 0)
            HandleIdentityTabClick(x, y);
        else if (_activeTab == 1)
            HandleClothingTabClick(x, y);
        else
            HandlePersonalityTabClick(x, y);
    }

    private void SwitchTab(int tabIdx)
    {
        if (_activeTab != tabIdx)
        {
            _activeDragPicker = null;
            _activeDragChannel = -1;
            if (tabIdx != 0)
                ReleaseTextBoxes();
            _activeTab = tabIdx;
            BuildGamepadComponents();
        }
        Game1.playSound("smallSelect");
    }

    private void HandleIdentityTabClick(int x, int y)
    {
        if (_nameDiceBtn.Contains(x, y))
        {
            string[] pool = (_draft.Appearance.Pronouns ?? string.Empty).ToLowerInvariant() switch
            {
                "male" => RandomBoyNames,
                "neutral" => RandomNeutralNames,
                _ => RandomGirlNames
            };
            string current = (_nameBox.Text ?? string.Empty).Trim();
            string picked = pool[Game1.random.Next(pool.Length)];
            if (pool.Length > 1 && string.Equals(picked, current, StringComparison.OrdinalIgnoreCase))
            {
                picked = pool[(Array.IndexOf(pool, picked) + 1) % pool.Length];
            }
            _draft.DisplayName = picked;
            _nameBox.Text = picked;
            Game1.playSound("drumkit6");
            return;
        }

        if (_parentDadBtn.Contains(x, y))
        {
            _draft.ParentTitle = I18n.Get("grown_child.parent_title.dad");
            _parentTitleBox.Text = _draft.ParentTitle;
            Game1.playSound("smallSelect");
            return;
        }
        if (_parentMomBtn.Contains(x, y))
        {
            _draft.ParentTitle = I18n.Get("grown_child.parent_title.mom");
            _parentTitleBox.Text = _draft.ParentTitle;
            Game1.playSound("smallSelect");
            return;
        }
        if (_parentMyNameBtn.Contains(x, y))
        {
            _draft.ParentTitle = !string.IsNullOrWhiteSpace(_owner?.displayName)
                ? _owner.displayName
                : (!string.IsNullOrWhiteSpace(_owner?.Name) ? _owner.Name : I18n.Get("grown_child.parent_title.neutral"));
            _parentTitleBox.Text = _draft.ParentTitle;
            Game1.playSound("smallSelect");
            return;
        }
        if (_hasSpouse && _spouseTitleBox != null)
        {
            if (_spouseDadBtn.Contains(x, y))
            {
                _draft.SpouseParentTitle = I18n.Get("grown_child.parent_title.dad");
                _spouseTitleBox.Text = _draft.SpouseParentTitle;
                Game1.playSound("smallSelect");
                return;
            }
            if (_spouseMomBtn.Contains(x, y))
            {
                _draft.SpouseParentTitle = I18n.Get("grown_child.parent_title.mom");
                _spouseTitleBox.Text = _draft.SpouseParentTitle;
                Game1.playSound("smallSelect");
                return;
            }
            if (_spouseNameBtn.Contains(x, y))
            {
                _draft.SpouseParentTitle = !string.IsNullOrWhiteSpace(_spouseDisplayName)
                    ? _spouseDisplayName
                    : I18n.Get("grown_child.parent_title.mom");
                _spouseTitleBox.Text = _draft.SpouseParentTitle;
                Game1.playSound("smallSelect");
                return;
            }
        }

        if (_genderPrevBtn.Contains(x, y) || _genderNextBtn.Contains(x, y) || _genderValueRect.Contains(x, y))
        {
            int dir = _genderPrevBtn.Contains(x, y) ? -1 : 1;
            CycleGender(dir);
            return;
        }

        if (HandleSelectorListClick(_identitySelectors, x, y))
            return;
        HandleHsbPickerClick(_identityColorPickers, x, y);
    }

    private void HandleClothingTabClick(int x, int y)
    {
        if (HandleSelectorListClick(_clothingSelectors, x, y))
            return;
        HandleHsbPickerClick(_clothingColorPickers, x, y);
    }

    private bool HandleSelectorListClick(
        List<(string Key, int ColX, Rectangle Prev, Rectangle Next, Rectangle ValRect)> list,
        int x,
        int y)
    {
        foreach (var (key, _, prev, next, _) in list)
        {
            int delta = prev.Contains(x, y) ? -1 : (next.Contains(x, y) ? 1 : 0);
            if (delta == 0) continue;

            switch (key)
            {
                case "skin":
                    _draft.Appearance.SkinIndex = Wrap(_draft.Appearance.SkinIndex + delta, _skinCount);
                    break;
                case "hair":
                    _draft.Appearance.HairStyle = Wrap(_draft.Appearance.HairStyle + delta, _hairCount);
                    break;
                case "shirt":
                {
                    int cur = Math.Max(0, _shirtIds.IndexOf(_draft.Appearance.ShirtId));
                    _draft.Appearance.ShirtId = _shirtIds[Wrap(cur + delta, _shirtIds.Count)];
                    break;
                }
                case "pants":
                {
                    int cur = Math.Max(0, _pantsIds.IndexOf(_draft.Appearance.PantsId));
                    _draft.Appearance.PantsId = _pantsIds[Wrap(cur + delta, _pantsIds.Count)];
                    break;
                }
                case "shoes":
                    _draft.Appearance.ShoeColorIndex = Wrap(_draft.Appearance.ShoeColorIndex + delta, _shoeCount);
                    break;
                case "accessory":
                {
                    int shifted = _draft.Appearance.AccessoryIndex + 1;
                    shifted = Wrap(shifted + delta, _accessoryCount + 1);
                    _draft.Appearance.AccessoryIndex = shifted - 1;
                    break;
                }
            }

            Game1.playSound("shwip");
            RefreshSpriteAndPortraitPreview();
            return true;
        }
        return false;
    }

    private bool HandleHsbPickerClick(List<HsbColorPickerWidget> list, int x, int y)
    {
        foreach (var w in list)
        {
            int channel = w.HitTestChannel(x, y, padY: w.Compact ? 5 : 6);
            if (channel < 0)
                continue;

            _activeDragPicker = w;
            _activeDragChannel = channel;
            w.ApplyChannelX(channel, x);
            SetColorHexForKey(w.Key, GrownChildAppearance.ToHexColor(w.GetColor()));
            Game1.playSound("shiny4");
            _previewRebuildPending = false;
            _previewRebuildCooldownMs = 45.0;
            RefreshSpriteAndPortraitPreview();
            return true;
        }
        return false;
    }

    private void HandlePersonalityTabClick(int x, int y)
    {
        if (_persPrevBtn.Contains(x, y) || _persNextBtn.Contains(x, y))
        {
            int dir = _persNextBtn.Contains(x, y) ? 1 : -1;
            int idx = Array.FindIndex(Personalities, p => p.Equals(_draft.PersonalityArchetype, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            _draft.PersonalityArchetype = Personalities[Wrap(idx + dir, Personalities.Length)];
            Game1.playSound("shwip");
            return;
        }

        if (_careerPrevBtn.Contains(x, y) || _careerNextBtn.Contains(x, y))
        {
            var careers = GrownChildCareerRegistry.GetRegisteredCareerIds();
            if (careers.Count > 0)
            {
                int dir = _careerNextBtn.Contains(x, y) ? 1 : -1;
                int idx = 0;
                for (int i = 0; i < careers.Count; i++)
                {
                    if (string.Equals(careers[i], _draft.CareerPath, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
                _draft.CareerPath = careers[Wrap(idx + dir, careers.Count)];
            }
            Game1.playSound("shwip");
            return;
        }

        if (_cavePrevBtn.Contains(x, y) || _caveNextBtn.Contains(x, y))
        {
            int dir = _caveNextBtn.Contains(x, y) ? 1 : -1;
            int idx = Array.FindIndex(CaveArchetypes, c => c.Equals(_draft.CaveArchetype, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 1;
            _draft.CaveArchetype = CaveArchetypes[Wrap(idx + dir, CaveArchetypes.Length)];
            _draft.AllowCaveCombat = _draft.CaveArchetype != nameof(CaveArchetype.ChildProtected);
            Game1.playSound("shwip");
            return;
        }

        if (_combatCheckHitRect.Contains(x, y))
        {
            _draft.AllowCaveCombat = !_draft.AllowCaveCombat;
            Game1.playSound("smallSelect");
            return;
        }

        if (_bdaySeasonPrevBtn.Contains(x, y) || _bdaySeasonNextBtn.Contains(x, y))
        {
            int dir = _bdaySeasonNextBtn.Contains(x, y) ? 1 : -1;
            int idx = Array.FindIndex(Seasons, s => s.Equals(_draft.BirthdaySeason, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            _draft.BirthdaySeason = Seasons[Wrap(idx + dir, Seasons.Length)];
            Game1.playSound("shwip");
            return;
        }

        if (_bdayDayPrevBtn.Contains(x, y) || _bdayDayNextBtn.Contains(x, y))
        {
            int dir = _bdayDayNextBtn.Contains(x, y) ? 1 : -1;
            int d = _draft.BirthdayDay + dir;
            if (d < 1) d = 28;
            if (d > 28) d = 1;
            _draft.BirthdayDay = d;
            Game1.playSound("shwip");
            return;
        }
    }

    private void OpenPortraitPicker()
    {
        _activeDragPicker = null;
        _activeDragChannel = -1;
        SyncTextBoxesToDraft();
        ReleaseTextBoxes();
        Game1.playSound("smallSelect");
        _suppressDisposeForSubmenu = true;

        try
        {
            var picker = new GrownChildPortraitPickerMenu(
                _owner,
                _draft,
                onPortraitChosen: chosenId =>
                {
                    _draft.Appearance.PortraitId = chosenId ?? string.Empty;
                    _suppressDisposeForSubmenu = false;
                    RecalculateLayout();
                    RefreshPortraitPreviewOnly();
                    Game1.activeClickableMenu = this;
                },
                onCancel: () =>
                {
                    _suppressDisposeForSubmenu = false;
                    RecalculateLayout();
                    Game1.activeClickableMenu = this;
                },
                onEmergencyClose: () =>
                {
                    _suppressDisposeForSubmenu = false;
                    ReleaseTextBoxes();
                    DisposePreviews();
                });

            Game1.activeClickableMenu = picker;
        }
        catch (Exception ex)
        {
            _suppressDisposeForSubmenu = false;
            ModEntry.ModMonitor?.Log($"[GrownChildren][Creator] Failed to open Portrait Picker: {ex}", StardewModdingAPI.LogLevel.Error);
        }
    }

    private void CycleGender(int dir)
    {
        string[] genders = { "Female", "Male", "Neutral" };
        int idx = Array.FindIndex(genders, g => g.Equals(_draft.Appearance.Pronouns, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = _draft.Appearance.IsMale ? 1 : 0;
        idx = (idx + dir + genders.Length) % genders.Length;

        string nextPronouns = genders[idx];
        bool nextIsMale = string.Equals(nextPronouns, "Male", StringComparison.OrdinalIgnoreCase);
        _draft.Appearance.Pronouns = nextPronouns;
        _draft.Appearance.IsMale = nextIsMale;

        // v8.9.7 Keep visual look genuinely synchronized when switching Female <-> Male:
        // update default hair, default dyeable pullover (1176 M <-> 1177 F), default shirt tint, and clear opposite-gender curated portrait!
        if (!nextIsMale)
        {
            if (_draft.Appearance.HairStyle < 16)
                _draft.Appearance.HairStyle = 18;
            if (string.Equals(_draft.Appearance.ShirtId, GrownChildSpriteBaker.DefaultDyeableShirtId, StringComparison.OrdinalIgnoreCase))
                _draft.Appearance.ShirtId = GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale: false);
            if (string.Equals(_draft.Appearance.ShirtTintHex, "#4A78B5", StringComparison.OrdinalIgnoreCase))
                _draft.Appearance.ShirtTintHex = "#C95D79";
            if (GrownChildPortraitBankService.Instance.TryGetEntry(_draft.Appearance.PortraitId, out var pEntry)
                && pEntry != null && string.Equals(pEntry.Gender, "Male", StringComparison.OrdinalIgnoreCase))
            {
                _draft.Appearance.PortraitId = string.Empty;
            }
        }
        else
        {
            if (_draft.Appearance.HairStyle is 17 or 18)
                _draft.Appearance.HairStyle = 4;
            if (string.Equals(_draft.Appearance.ShirtId, GrownChildSpriteBaker.DefaultDyeableShirtIdFemale, StringComparison.OrdinalIgnoreCase))
                _draft.Appearance.ShirtId = GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale: true);
            if (string.Equals(_draft.Appearance.ShirtTintHex, "#C95D79", StringComparison.OrdinalIgnoreCase))
                _draft.Appearance.ShirtTintHex = "#4A78B5";
            if (GrownChildPortraitBankService.Instance.TryGetEntry(_draft.Appearance.PortraitId, out var pEntry)
                && pEntry != null && string.Equals(pEntry.Gender, "Female", StringComparison.OrdinalIgnoreCase))
            {
                _draft.Appearance.PortraitId = string.Empty;
            }
        }

        SyncAllHsbPickersFromDraft();
        Game1.playSound("shwip");
        RefreshSpriteAndPortraitPreview();
    }

    private void RandomizeLook()
    {
        var rng = Game1.random;
        _draft.Appearance.SkinIndex = rng.Next(0, Math.Max(1, _skinCount));
        if (!_draft.Appearance.IsMale && _hairCount > 16)
            _draft.Appearance.HairStyle = rng.Next(16, Math.Min(_hairCount, 56));
        else if (_draft.Appearance.IsMale)
            _draft.Appearance.HairStyle = rng.Next(0, Math.Min(_hairCount, 16));
        else
            _draft.Appearance.HairStyle = rng.Next(0, Math.Max(1, _hairCount));
        _draft.Appearance.HairColorHex = HairPalette[rng.Next(HairPalette.Length)];
        _draft.Appearance.EyeColorHex = EyePalette[rng.Next(EyePalette.Length)];
        var dyeableShirts = _shirtIds.Where(GrownChildSpriteBaker.IsShirtDyeable).ToList();
        if (dyeableShirts.Count > 0 && rng.NextDouble() < 0.85)
            _draft.Appearance.ShirtId = dyeableShirts[rng.Next(dyeableShirts.Count)];
        else
            _draft.Appearance.ShirtId = _shirtIds[rng.Next(_shirtIds.Count)];
        _draft.Appearance.ShirtTintHex = ClothesPalette[rng.Next(ClothesPalette.Length)];
        _draft.Appearance.PantsId = _pantsIds[rng.Next(_pantsIds.Count)];
        _draft.Appearance.PantsColorHex = ClothesPalette[rng.Next(ClothesPalette.Length)];
        _draft.Appearance.ShoeColorIndex = rng.Next(0, Math.Max(1, _shoeCount));
        // Youthful accessories only (>= 6: glasses/blush/etc., never facial hair 0..5)
        int accMax = Math.Min(19, _accessoryCount);
        _draft.Appearance.AccessoryIndex = (accMax > 6 && rng.NextDouble() < 0.25) ? rng.Next(6, accMax) : -1;
        SyncAllHsbPickersFromDraft();
    }
}
