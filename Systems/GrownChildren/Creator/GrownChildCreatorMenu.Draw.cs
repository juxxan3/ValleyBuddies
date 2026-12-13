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
    public override void draw(SpriteBatch b)
    {
        int mx = Game1.getMouseX(true);
        int my = Game1.getMouseY(true);

        if (_darkCinematicBackdrop)
        {
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, vw, vh), new Color(8, 7, 14) * 0.94f);
            foreach (var (pos, speed, size, phase) in _cinematicMotes)
            {
                float y = ((pos.Y - (float)(_cinematicElapsedSec * speed)) % vh + vh) % vh;
                float x = pos.X + (float)Math.Sin(_cinematicElapsedSec * 0.8 + phase) * 14f;
                float pulse = 0.35f + 0.45f * (float)(0.5 + 0.5 * Math.Sin(_cinematicElapsedSec * 1.9 + phase));
                int sz = Math.Max(3, (int)size);
                b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)y, sz, sz), new Color(255, 226, 150) * pulse);
            }
        }
        else
        {
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.65f);
        }

        // Main Stardew box
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, width, height, Color.White);

        // Crisp native title
        string titleKey = _mode switch
        {
            CreatorMode.EditExisting => "grown_child.creator.title_edit",
            CreatorMode.QaPreview => "grown_child.creator.title_preview",
            _ => "grown_child.creator.title_create"
        };
        string title = I18n.Get(titleKey);
        SpriteFont titleFont = Game1.dialogueFont.MeasureString(title).X <= width - 120 ? Game1.dialogueFont : Game1.smallFont;
        Vector2 tSz = titleFont.MeasureString(title);
        GrownChildUiText.Draw(b, title, titleFont,
            new Vector2(xPositionOnScreen + (width - tSz.X) / 2f, yPositionOnScreen + 24),
            Game1.textColor);

        // Left panel: Live Stage
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _leftPanelRect.X, _leftPanelRect.Y, _leftPanelRect.Width, _leftPanelRect.Height,
            new Color(246, 232, 205), 1f, drawShadow: false);

        // Sprite pedestal
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _spriteStageRect.X, _spriteStageRect.Y, _spriteStageRect.Width, _spriteStageRect.Height,
            new Color(216, 238, 194), 1f, drawShadow: false);

        if (_previewSpriteTex != null && !_previewSpriteTex.IsDisposed)
        {
            Rectangle src = new Rectangle(_walkAnimStep * 16, _previewRow * 32, 16, 32);
            int sprH = Math.Min(128, Math.Max(64, _spriteStageRect.Height - 12));
            int sprW = sprH / 2;
            Rectangle dst = new Rectangle(
                _spriteStageRect.X + (_spriteStageRect.Width - sprW) / 2,
                _spriteStageRect.Y + (_spriteStageRect.Height - sprH) / 2,
                sprW,
                sprH);
            b.Draw(_previewSpriteTex, dst, src, Color.White);
        }

        DrawNativeArrow(b, _rotLeftBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _rotRightBtn, isRight: true, mx, my);
        DrawNativeButton(b, _walkToggleBtn, I18n.Get(_isWalkingPreview ? "grown_child.creator.walking" : "grown_child.creator.idle"), Color.White, false, mx, my);
        DrawNativeButton(b, _randomBtn, I18n.Get("grown_child.creator.randomize"), new Color(255, 234, 178), false, mx, my);

        // Portrait thumbnail
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _portraitThumbRect.X, _portraitThumbRect.Y, _portraitThumbRect.Width, _portraitThumbRect.Height,
            Color.White, 1f, drawShadow: false);

        if (_previewPortraitTex != null && !_previewPortraitTex.IsDisposed)
        {
            Rectangle dstP = new Rectangle(_portraitThumbRect.X + 10, _portraitThumbRect.Y + 10, _portraitThumbRect.Width - 20, _portraitThumbRect.Height - 20);
            b.Draw(_previewPortraitTex, dstP, new Rectangle(0, 0, 64, 64), Color.White);
        }

        DrawNativeButton(b, _selectPortraitBtn, I18n.Get("grown_child.creator.select_portrait"), new Color(255, 224, 152), true, mx, my);

        var badgeCareerMod = GrownChildCareerRegistry.Resolve(_draft);
        string badgeCareer = I18n.Get(badgeCareerMod.DisplayNameI18nKey);
        string badgeLabel = I18n.Get("grown_child.creator.career_badge", new { career = badgeCareer });
        Color badgeTint = badgeCareerMod.CreatorBadgeTint;
        DrawFittedButton(b, _careerBadgeBtn, badgeLabel, badgeTint, bold: true, padX: 12, mx, my);

        // 3 Right panel tabs
        DrawNativeButton(b, _tabIdentityBtn, I18n.Get("grown_child.creator.tab.identity"),
            _activeTab == 0 ? new Color(255, 226, 158) : new Color(236, 220, 194), _activeTab == 0, mx, my);
        DrawNativeButton(b, _tabClothingBtn, I18n.Get("grown_child.creator.tab.clothing"),
            _activeTab == 1 ? new Color(255, 226, 158) : new Color(236, 220, 194), _activeTab == 1, mx, my);
        DrawNativeButton(b, _tabPersonalityBtn, I18n.Get("grown_child.creator.tab.personality"),
            _activeTab == 2 ? new Color(255, 226, 158) : new Color(236, 220, 194), _activeTab == 2, mx, my);

        // Right panel body
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _rightBodyRect.X, _rightBodyRect.Y, _rightBodyRect.Width, _rightBodyRect.Height,
            new Color(248, 236, 212), 1f, drawShadow: false);

        if (_activeTab == 0)
            DrawIdentityTab(b, mx, my);
        else if (_activeTab == 1)
            DrawClothingTab(b, mx, my);
        else
            DrawPersonalityTab(b, mx, my);

        // Bottom actions
        if (_cancelBtn != Rectangle.Empty)
        {
            DrawNativeButton(b, _cancelBtn, I18n.Get("grown_child.creator.cancel"), Color.White, false, mx, my);
        }
        string confirmLbl = _mode == CreatorMode.QaPreview
            ? I18n.Get("grown_child.creator.close_preview")
            : I18n.Get("grown_child.creator.confirm");
        Color confirmTint = _mode == CreatorMode.QaPreview ? new Color(232, 224, 210) : new Color(185, 238, 170);
        DrawNativeButton(b, _confirmBtn, confirmLbl, confirmTint, true, mx, my);

        upperRightCloseButton?.draw(b);
        drawMouse(b);
    }

    private void DrawIdentityTab(SpriteBatch b, int mx, int my)
    {
        // Row 1: Name + Dice Randomizer + Body/Gender
        GrownChildUiText.Draw(b, I18n.Get("grown_child.creator.name_label"), Game1.smallFont,
            new Vector2(_nameBox.X, _nameBox.Y - _tab0LabelOffsetY), Game1.textColor);
        _nameBox.Draw(b);

        bool diceHover = _nameDiceBtn.Contains(mx, my);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _nameDiceBtn.X, _nameDiceBtn.Y, _nameDiceBtn.Width, _nameDiceBtn.Height,
            diceHover ? Color.White : new Color(255, 234, 178), 1f, drawShadow: false);
        float diceScale = diceHover ? 2.6f : 2.4f;
        float dw = DiceSrc.Width * diceScale;
        float dh = DiceSrc.Height * diceScale;
        b.Draw(Game1.mouseCursors,
            new Vector2(_nameDiceBtn.X + (_nameDiceBtn.Width - dw) / 2f, _nameDiceBtn.Y + (_nameDiceBtn.Height - dh) / 2f),
            DiceSrc, Color.White, 0f, Vector2.Zero, diceScale, SpriteEffects.None, 0.9f);

        GrownChildUiText.Draw(b, I18n.Get("grown_child.creator.gender_label"), Game1.smallFont,
            new Vector2(_genderPrevBtn.X, _nameBox.Y - _tab0LabelOffsetY), Game1.textColor);
        DrawNativeArrow(b, _genderPrevBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _genderNextBtn, isRight: true, mx, my);
        DrawCenteredSmallText(b, _genderValueRect, GetGenderLabel(_draft.Appearance.Pronouns));

        // Row 2: ParentTitle + Quick Presets
        GrownChildUiText.Draw(b, I18n.Get("grown_child.creator.parent_title_label"), Game1.smallFont,
            new Vector2(_parentTitleBox.X, _parentTitleBox.Y - _tab0LabelOffsetY), Game1.textColor);
        _parentTitleBox.Draw(b);
        DrawNativeButton(b, _parentDadBtn, I18n.Get("grown_child.parent_title.dad"), Color.White, false, mx, my);
        DrawNativeButton(b, _parentMomBtn, I18n.Get("grown_child.parent_title.mom"), Color.White, false, mx, my);
        DrawNativeButton(b, _parentMyNameBtn, I18n.Get("grown_child.creator.parent_my_name"), Color.White, false, mx, my);

        // Row 3: Skin Tone + Hair Style
        DrawSelectorList(b, _identitySelectors, mx, my);

        // Row 4: Continuous HSB Hair Color + Eye Color Pickers
        DrawHsbPickerList(b, _identityColorPickers, mx, my);

        // Row 6 (when married): SpouseParentTitle + Quick Presets
        if (_hasSpouse && _spouseTitleBox != null)
        {
            GrownChildUiText.Draw(b, I18n.Get("grown_child.creator.spouse_title_label", new { spouseName = _spouseDisplayName }), Game1.smallFont,
                new Vector2(_spouseTitleBox.X, _spouseTitleBox.Y - _tab0LabelOffsetY), Game1.textColor);
            _spouseTitleBox.Draw(b);
            DrawNativeButton(b, _spouseDadBtn, I18n.Get("grown_child.parent_title.dad"), Color.White, false, mx, my);
            DrawNativeButton(b, _spouseMomBtn, I18n.Get("grown_child.parent_title.mom"), Color.White, false, mx, my);
            DrawNativeButton(b, _spouseNameBtn, _spouseDisplayName, Color.White, false, mx, my);
        }
    }

    private void DrawClothingTab(SpriteBatch b, int mx, int my)
    {
        DrawSelectorList(b, _clothingSelectors, mx, my);
        DrawHsbPickerList(b, _clothingColorPickers, mx, my);
    }

    private void DrawSelectorList(
        SpriteBatch b,
        List<(string Key, int ColX, Rectangle Prev, Rectangle Next, Rectangle ValRect)> list,
        int mx,
        int my)
    {
        foreach (var (key, colX, prev, next, valRect) in list)
        {
            string lbl = I18n.Get($"grown_child.creator.field.{key}");
            float maxLblW = Math.Max(60f, prev.X - colX - 6f);
            DrawLeftSmallText(b, lbl, new Vector2(colX, prev.Y + (prev.Height - 26) / 2f), maxLblW);
            DrawNativeArrow(b, prev, isRight: false, mx, my);
            DrawNativeArrow(b, next, isRight: true, mx, my);
            DrawCenteredSmallText(b, valRect, GetSelectorCounterText(key));
        }
    }

    private void DrawHsbPickerList(SpriteBatch b, List<HsbColorPickerWidget> list, int mx, int my)
    {
        string hueLbl = I18n.Get("grown_child.creator.color.hue");
        string satLbl = I18n.Get("grown_child.creator.color.sat");
        string valLbl = I18n.Get("grown_child.creator.color.val");

        foreach (var w in list)
        {
            // Subtle recessed card frame (native Stardew parchment)
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                w.Bounds.X, w.Bounds.Y, w.Bounds.Width, w.Bounds.Height,
                new Color(255, 246, 224), 1f, drawShadow: false);

            bool isFixedShirt = string.Equals(w.Key, "shirt_color", StringComparison.Ordinal)
                && !GrownChildSpriteBaker.IsShirtDyeable(_draft.Appearance.ShirtId);

            string lbl = I18n.Get($"grown_child.creator.field.{w.Key}");
            DrawLeftSmallText(b, lbl, new Vector2(w.LabelX, w.LabelY), w.LabelMaxW);

            if (isFixedShirt && !w.Compact)
            {
                string fixedNote = I18n.Get("grown_child.creator.shirt_fixed_color");
                float actualLblW = Math.Min(w.LabelMaxW, Game1.smallFont.MeasureString(lbl).X);
                float noteLeft = w.LabelX + actualLblW + 12f;
                float noteMaxW = Math.Max(80f, w.Bounds.Right - 14f - noteLeft);
                Vector2 noteSz = Game1.smallFont.MeasureString(fixedNote);
                float noteScale = noteSz.X > noteMaxW ? Math.Clamp(noteMaxW / noteSz.X, 0.72f, 0.90f) : 0.90f;
                string fittedNote = fixedNote;
                if (noteSz.X * noteScale > noteMaxW)
                {
                    float unscaledCap = noteMaxW / noteScale;
                    const string ell = "...";
                    float ellW = Game1.smallFont.MeasureString(ell).X;
                    int lo = 0, hi = fixedNote.Length;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (Game1.smallFont.MeasureString(fixedNote.Substring(0, mid).TrimEnd()).X + ellW <= unscaledCap) lo = mid;
                        else hi = mid - 1;
                    }
                    fittedNote = lo > 0 ? fixedNote.Substring(0, lo).TrimEnd() + ell : ell;
                    noteSz = Game1.smallFont.MeasureString(fittedNote);
                }
                float noteX = Math.Max(noteLeft, w.Bounds.Right - 14f - noteSz.X * noteScale);
                GrownChildUiText.Draw(b, fittedNote, Game1.smallFont,
                    new Vector2(noteX, w.LabelY + 2f),
                    new Color(148, 72, 34), noteScale);
            }

            // Live Color Swatch Preview Box
            Color chosenCol = w.GetColor();
            b.Draw(Game1.staminaRect, new Rectangle(w.SwatchRect.X - 2, w.SwatchRect.Y - 2, w.SwatchRect.Width + 4, w.SwatchRect.Height + 4), new Color(76, 46, 24));
            b.Draw(Game1.staminaRect, w.SwatchRect, isFixedShirt ? chosenCol * 0.45f : chosenCol);

            float alpha = isFixedShirt ? 0.50f : 1.0f;
            DrawHsbBar(b, w.HueTrack, 0, w, w.Compact ? "H" : hueLbl, alpha, mx, my);
            DrawHsbBar(b, w.SatTrack, 1, w, w.Compact ? "S" : satLbl, alpha, mx, my);
            DrawHsbBar(b, w.ValTrack, 2, w, w.Compact ? "V" : valLbl, alpha, mx, my);
        }
    }

    private static void DrawHsbBar(
        SpriteBatch b,
        Rectangle track,
        int channel,
        HsbColorPickerWidget w,
        string chanLabel,
        float alpha,
        int mx,
        int my)
    {
        if (track.Width <= 4 || track.Height <= 2) return;

        // Channel label to the left of the bar
        float lblScale = w.Compact ? 0.72f : 0.80f;
        Vector2 cSz = Game1.smallFont.MeasureString(chanLabel) * lblScale;
        float lblX = w.Compact ? (w.Bounds.X + 10f) : (w.SwatchRect.Right + 12f);
        float lblY = track.Y + (track.Height - cSz.Y) / 2f;
        GrownChildUiText.Draw(b, chanLabel, Game1.smallFont, new Vector2(lblX, lblY), new Color(92, 58, 30) * alpha, lblScale);

        // Dark frame around bar
        b.Draw(Game1.staminaRect, new Rectangle(track.X - 2, track.Y - 2, track.Width + 4, track.Height + 4), new Color(72, 44, 22) * alpha);

        // Smooth HSB gradient strips (zero RenderTarget2D)
        int segments = Math.Clamp(track.Width / 6, 20, 48);
        for (int i = 0; i < segments; i++)
        {
            int sx = track.X + (i * track.Width) / segments;
            int ex = track.X + ((i + 1) * track.Width) / segments;
            int sw = Math.Max(1, ex - sx);
            float t = (i + 0.5f) / segments;

            Color segCol = channel switch
            {
                0 => HsbColorPickerWidget.HsvToRgb(t * 360f, 1f, 1f),
                1 => HsbColorPickerWidget.HsvToRgb(w.Hue, t, Math.Max(0.2f, w.Value)),
                _ => HsbColorPickerWidget.HsvToRgb(w.Hue, w.Saturation, t)
            };
            b.Draw(Game1.staminaRect, new Rectangle(sx, track.Y, sw, track.Height), segCol * alpha);
        }

        // Crisp draggable thumb knob
        float normVal = channel switch
        {
            0 => Math.Clamp(w.Hue / 359.5f, 0f, 1f),
            1 => Math.Clamp(w.Saturation, 0f, 1f),
            _ => Math.Clamp(w.Value, 0f, 1f)
        };
        int knobW = w.Compact ? 10 : 12;
        int knobH = track.Height + 6;
        int knobX = track.X + (int)Math.Round(normVal * track.Width) - knobW / 2;
        int knobY = track.Y - 3;
        bool hovered = mx >= track.X - 6 && mx <= track.Right + 6 && my >= track.Y - 4 && my <= track.Bottom + 4;
        Color knobOutline = hovered ? Color.Gold : new Color(62, 34, 16);
        b.Draw(Game1.staminaRect, new Rectangle(knobX - 2, knobY - 2, knobW + 4, knobH + 4), knobOutline);
        b.Draw(Game1.staminaRect, new Rectangle(knobX, knobY, knobW, knobH), Color.White);
        b.Draw(Game1.staminaRect, new Rectangle(knobX + 2, knobY + 2, knobW - 4, knobH - 4), w.GetColor());
    }

    private void DrawPersonalityTab(SpriteBatch b, int mx, int my)
    {
        int lx = _rightBodyRect.X + 20;
        float maxLblW = Math.Max(100f, _persPrevBtn.X - lx - 8f);

        // Personality selector
        DrawLeftSmallText(b, I18n.Get("grown_child.creator.personality_label"), new Vector2(lx, _persPrevBtn.Y + 6), maxLblW);
        DrawNativeArrow(b, _persPrevBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _persNextBtn, isRight: true, mx, my);
        DrawCenteredSmallText(b, _persValRect, I18n.Get($"grown_child.personality.{_draft.PersonalityArchetype.ToLowerInvariant()}.name"));

        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _persDescRect.X, _persDescRect.Y, _persDescRect.Width, _persDescRect.Height,
            new Color(255, 248, 232), 1f, drawShadow: false);
        DrawWrappedDescFit(b, I18n.Get($"grown_child.personality.{_draft.PersonalityArchetype.ToLowerInvariant()}.desc"), _persDescRect, padX: 14, padY: 8);

        // Career / Dream selector (registry-driven)
        var careerMod = GrownChildCareerRegistry.Resolve(_draft);
        DrawLeftSmallText(b, I18n.Get("grown_child.creator.field.career"), new Vector2(lx, _careerPrevBtn.Y + 6), maxLblW);
        DrawNativeArrow(b, _careerPrevBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _careerNextBtn, isRight: true, mx, my);
        DrawCenteredSmallText(b, _careerValRect, I18n.Get(careerMod.DisplayNameI18nKey));

        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            _careerDescRect.X, _careerDescRect.Y, _careerDescRect.Width, _careerDescRect.Height,
            new Color(246, 252, 234), 1f, drawShadow: false);
        DrawWrappedDescFit(b, I18n.Get(careerMod.DescriptionI18nKey), _careerDescRect, padX: 14, padY: 6);

        // Cave archetype
        DrawLeftSmallText(b, I18n.Get("grown_child.creator.cave_style_label"), new Vector2(lx, _cavePrevBtn.Y + 6), maxLblW);
        DrawNativeArrow(b, _cavePrevBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _caveNextBtn, isRight: true, mx, my);
        DrawCenteredSmallText(b, _caveValRect, I18n.Get($"grown_child.cave.{_draft.CaveArchetype.ToLowerInvariant()}"));

        // Official Stardew Valley checkbox for AllowCaveCombat
        Rectangle chkSrc = _draft.AllowCaveCombat ? CheckboxCheckedSrc : CheckboxUncheckedSrc;
        b.Draw(Game1.mouseCursors, new Vector2(_combatBoxRect.X, _combatBoxRect.Y), chkSrc, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.9f);
        DrawLeftSmallText(b, I18n.Get("grown_child.creator.allow_combat"),
            new Vector2(_combatBoxRect.Right + 14, _combatBoxRect.Y + 4),
            Math.Max(140f, _combatCheckHitRect.Right - _combatBoxRect.Right - 18f));

        // Birthday season & day
        DrawLeftSmallText(b, I18n.Get("grown_child.creator.birthday_label"), new Vector2(lx, _bdaySeasonPrevBtn.Y + 6), maxLblW);
        DrawNativeArrow(b, _bdaySeasonPrevBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _bdaySeasonNextBtn, isRight: true, mx, my);
        DrawCenteredSmallText(b, _bdaySeasonValRect, I18n.Get($"grown_child.season.{_draft.BirthdaySeason.ToLowerInvariant()}"));

        DrawNativeArrow(b, _bdayDayPrevBtn, isRight: false, mx, my);
        DrawNativeArrow(b, _bdayDayNextBtn, isRight: true, mx, my);
        DrawCenteredSmallText(b, _bdayDayValRect, _draft.BirthdayDay.ToString());
    }

    private static void DrawWrappedDescFit(SpriteBatch b, string rawText, Rectangle box, int padX, int padY)
    {
        int innerW = Math.Max(100, box.Width - padX * 2);
        int innerH = Math.Max(36, box.Height - padY * 2);
        float scale = 1.0f;
        string wrapped = Game1.parseText(rawText, Game1.smallFont, innerW);
        Vector2 sz = Game1.smallFont.MeasureString(wrapped);

        // Keep crisp 1.0f Game1.smallFont on standard viewports; only gentle >=0.92f fit on very short <520px screens
        if (sz.Y > innerH && Game1.uiViewport.Height < 520)
        {
            scale = Math.Clamp(innerH / sz.Y, 0.92f, 1.0f);
            wrapped = Game1.parseText(rawText, Game1.smallFont, (int)(innerW / scale));
            sz = Game1.smallFont.MeasureString(wrapped) * scale;
        }

        float drawY = box.Y + Math.Max(4f, (box.Height - sz.Y) / 2f);
        GrownChildUiText.Draw(b, wrapped, Game1.smallFont, new Vector2(box.X + padX, drawY), Game1.textColor, scale);
    }

    private static void DrawNativeArrow(SpriteBatch b, Rectangle rect, bool isRight, int mx, int my)
    {
        bool hovered = rect.Contains(mx, my);
        float scale = hovered ? 3.8f : 3.5f;
        Rectangle src = isRight ? RightArrowSrc : LeftArrowSrc;
        float drawW = src.Width * scale;
        float drawH = src.Height * scale;
        Vector2 pos = new Vector2(rect.X + (rect.Width - drawW) / 2f, rect.Y + (rect.Height - drawH) / 2f);
        b.Draw(Game1.mouseCursors, pos, src, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.9f);
    }

    private static void DrawLeftSmallText(SpriteBatch b, string text, Vector2 pos, float maxWidth)
    {
        Vector2 sz = Game1.smallFont.MeasureString(text);
        float scale = sz.X > maxWidth ? Math.Clamp(maxWidth / sz.X, 0.85f, 1.0f) : 1.0f;
        GrownChildUiText.Draw(b, text, Game1.smallFont, pos, Game1.textColor, scale);
    }

    private static void DrawCenteredSmallText(SpriteBatch b, Rectangle rect, string text)
    {
        Vector2 sz = Game1.smallFont.MeasureString(text);
        float maxW = Math.Max(20f, rect.Width - 6f);
        float scale = sz.X > maxW ? Math.Clamp(maxW / sz.X, 0.85f, 1.0f) : 1.0f;
        Vector2 pos = new Vector2(rect.X + (rect.Width - sz.X * scale) / 2f, rect.Y + (rect.Height - sz.Y * scale) / 2f + 1f);
        GrownChildUiText.Draw(b, text, Game1.smallFont, pos, Game1.textColor, scale);
    }

    private static void DrawNativeButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool bold, int mx, int my)
    {
        bool hovered = rect.Contains(mx, my);
        Color boxTint = hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint;
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);
        Vector2 sz = Game1.smallFont.MeasureString(label);
        float maxW = Math.Max(24f, rect.Width - 26f);
        float scale = sz.X > maxW ? Math.Clamp(maxW / sz.X, 0.88f, 1.0f) : 1.0f;
        Vector2 pos = new Vector2(rect.X + (rect.Width - sz.X * scale) / 2f, rect.Y + (rect.Height - sz.Y * scale) / 2f + 1f);
        GrownChildUiText.Draw(b, label, Game1.smallFont, pos, bold ? new Color(72, 34, 14) : Game1.textColor, scale);
    }

    private static void DrawFittedButton(SpriteBatch b, Rectangle rect, string label, Color tint, bool bold, int padX, int mx, int my)
    {
        bool hovered = rect.Contains(mx, my);
        Color boxTint = hovered ? Color.Lerp(tint, Color.White, 0.25f) : tint;
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), rect.X, rect.Y, rect.Width, rect.Height, boxTint, 1f, drawShadow: false);
        DrawFittedText(b, rect, label, bold ? new Color(72, 34, 14) : Game1.textColor, padX);
    }

    private static void DrawFittedText(SpriteBatch b, Rectangle rect, string text, Color color, int padX = 12)
    {
        if (string.IsNullOrEmpty(text))
            return;

        float maxW = Math.Max(20f, rect.Width - padX * 2f);
        Vector2 sz = Game1.smallFont.MeasureString(text);
        float scale = sz.X > maxW ? Math.Clamp(maxW / sz.X, 0.62f, 1.0f) : 1.0f;
        string fitted = text;

        if (sz.X * scale > maxW)
        {
            const string ell = "...";
            int lo = 1;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                string cand = text.Substring(0, mid).TrimEnd() + ell;
                if (Game1.smallFont.MeasureString(cand).X * scale <= maxW)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            fitted = lo > 0 ? text.Substring(0, lo).TrimEnd() + ell : ell;
            sz = Game1.smallFont.MeasureString(fitted);
        }

        Vector2 pos = new Vector2(
            rect.X + (rect.Width - sz.X * scale) / 2f,
            rect.Y + (rect.Height - sz.Y * scale) / 2f + 1f);
        GrownChildUiText.Draw(b, fitted, Game1.smallFont, pos, color, scale);
    }
}
