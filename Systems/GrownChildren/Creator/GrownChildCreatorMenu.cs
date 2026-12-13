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

/// <summary>
/// Native Stardew-style in-game Character Creator for growing a vanilla toddler Child into a full Valley Buddies NPC,
/// re-editing an existing grown child at any time, or previewing in QA mode.
/// 3 spacious tabs (Identity, Clothing, Personality), native Game1.mouseCursors arrows & checkbox,
/// crisp Game1.smallFont 1.0f typography, 100% CPU-baked previews (0 RenderTarget2D), and strict Texture2D Dispose lifecycle.
/// </summary>
public sealed partial class GrownChildCreatorMenu : IClickableMenu
{
    public enum CreatorMode
    {
        CreateFromToddler,
        EditExisting,
        QaPreview
    }

    private static readonly Rectangle LeftArrowSrc = new(352, 495, 12, 11);
    private static readonly Rectangle RightArrowSrc = new(365, 495, 12, 11);
    private static readonly Rectangle CheckboxUncheckedSrc = new(227, 425, 9, 9);
    private static readonly Rectangle CheckboxCheckedSrc = new(236, 425, 9, 9);
    private static readonly Rectangle DiceSrc = new(381, 361, 10, 10);

    private static readonly string[] RandomBoyNames = { "Leo", "Noah", "Lucas", "Oliver", "Milo", "Theo", "Liam", "Hugo" };
    private static readonly string[] RandomGirlNames = { "Luna", "Maya", "Sofia", "Clara", "Nora", "Emma", "Alma", "Iris" };
    private static readonly string[] RandomNeutralNames = { "Alex", "Sam", "Robin", "Quinn", "Rio", "Sky", "Sage", "Kai" };

    private static readonly string[] HairPalette =
    {
        "#1E1B18", "#3B2618", "#5A3825", "#8B5A2B", "#C88A3B", "#E6C25A",
        "#A63A2B", "#D96B38", "#C9B9A6", "#8E44AD", "#D46A92", "#2E9CCA",
        "#3A8E62", "#E8E8EE"
    };

    private static readonly string[] EyePalette =
    {
        "#2A1E17", "#5A3825", "#2E6F40", "#3A7D44", "#2B6CB0", "#4FA3D1",
        "#7A4BA8", "#A85532", "#5F6B75", "#C48A28"
    };

    private static readonly string[] ClothesPalette =
    {
        "#FFFFFF", "#2B2D42", "#4A78B5", "#2E4F7A", "#3B7A57", "#6B8E23",
        "#C95D79", "#B83B3B", "#D97B29", "#E0B43C", "#7C5295", "#5B3E31",
        "#8D99AE", "#D8C3A5"
    };

    private static readonly string[] Personalities = { "Adventurous", "Cozy", "Scholarly", "Shy", "Playful" };
    private static readonly string[] CaveArchetypes = { "Vanguard", "MinerArtisan", "SupportHealer", "TechnicalArcane", "CautiousFortune", "ChildProtected" };
    private static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };

    private readonly CreatorMode _mode;
    private readonly Farmer _owner;
    private readonly GrownChildProfile _draft;
    private readonly Action<GrownChildProfile> _onConfirmed;
    private readonly bool _darkCinematicBackdrop;
    private readonly List<(Vector2 Pos, float Speed, float Size, float Phase)> _cinematicMotes = new();
    private double _cinematicElapsedSec;

    // Safe vanilla catalogs
    private readonly int _skinCount;
    private readonly int _shoeCount;
    private readonly int _hairCount;
    private readonly int _accessoryCount;
    private readonly List<string> _shirtIds;
    private readonly List<string> _pantsIds;

    // Live CPU preview textures (strictly Disposed on change & exit)
    private Texture2D? _previewSpriteTex;
    private Texture2D? _previewPortraitTex;
    private bool _suppressDisposeForSubmenu;
    private bool _confirmedInvoked;

    // Animation state (GameTime-driven, 0 Game1.ticks)
    private int _previewRow = 0; // 0=Down, 1=Right, 2=Up, 3=Left
    private bool _isWalkingPreview = true;
    private int _walkAnimStep = 0;
    private double _walkAnimTimerMs = 0;

    // Active tab: 0 = Identity, 1 = Clothing, 2 = Personality
    private int _activeTab = 0;

    // Text inputs
    private TextBox _nameBox = null!;
    private TextBox _parentTitleBox = null!;
    private TextBox? _spouseTitleBox;
    private bool _hasSpouse;
    private string _spouseDisplayName = string.Empty;
    private int _tab0LabelOffsetY = 30;

    // Layout rects
    private Rectangle _leftPanelRect;
    private Rectangle _rightPanelRect;
    private Rectangle _rightBodyRect;
    private Rectangle _spriteStageRect;
    private Rectangle _rotLeftBtn;
    private Rectangle _rotRightBtn;
    private Rectangle _walkToggleBtn;
    private Rectangle _randomBtn;
    private Rectangle _portraitThumbRect;
    private Rectangle _selectPortraitBtn;

    private Rectangle _tabIdentityBtn;
    private Rectangle _tabClothingBtn;
    private Rectangle _tabPersonalityBtn;

    // Tab 0 (Identity) controls
    private Rectangle _nameDiceBtn;
    private Rectangle _parentDadBtn;
    private Rectangle _parentMomBtn;
    private Rectangle _parentMyNameBtn;
    private Rectangle _spouseDadBtn;
    private Rectangle _spouseMomBtn;
    private Rectangle _spouseNameBtn;
    private Rectangle _genderPrevBtn;
    private Rectangle _genderNextBtn;
    private Rectangle _genderValueRect;
    private sealed class HsbColorPickerWidget
    {
        public string Key { get; init; } = string.Empty;
        public Rectangle Bounds { get; set; }
        public Rectangle SwatchRect { get; set; }
        public Rectangle HueTrack { get; set; }
        public Rectangle SatTrack { get; set; }
        public Rectangle ValTrack { get; set; }
        public float Hue { get; set; }        // 0..360
        public float Saturation { get; set; } // 0..1
        public float Value { get; set; }      // 0..1
        public bool Compact { get; set; }
        public int LabelX { get; set; }
        public int LabelY { get; set; }
        public float LabelMaxW { get; set; }

        public void SetFromColor(Color c)
        {
            RgbToHsv(c, out float h, out float s, out float v);
            Hue = h;
            Saturation = s;
            Value = v;
        }

        public Color GetColor() => HsvToRgb(Hue, Saturation, Value);

        public Rectangle GetTrack(int channel) => channel switch
        {
            0 => HueTrack,
            1 => SatTrack,
            _ => ValTrack
        };

        public int HitTestChannel(int x, int y, int padY = 5)
        {
            // v8.9.2 Exact unpadded hit test first so tightly spaced compact/Android tracks never grab a neighboring slider
            if (HitTrack(HueTrack, x, y, 0)) return 0;
            if (HitTrack(SatTrack, x, y, 0)) return 1;
            if (HitTrack(ValTrack, x, y, 0)) return 2;

            int bestChannel = -1;
            int bestDist = int.MaxValue;
            for (int c = 0; c < 3; c++)
            {
                Rectangle tr = GetTrack(c);
                if (!HitTrack(tr, x, y, padY)) continue;
                int dist = Math.Abs(y - tr.Center.Y);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestChannel = c;
                }
            }
            return bestChannel;
        }

        private static bool HitTrack(Rectangle track, int x, int y, int padY)
        {
            return track.Width > 0 && track.Height > 0
                && x >= track.X - 8 && x <= track.Right + 8
                && y >= track.Y - padY && y <= track.Bottom + padY;
        }

        public bool ApplyChannelX(int channel, int x)
        {
            Rectangle track = GetTrack(channel);
            if (track.Width <= 1) return false;
            float t = Math.Clamp((x - track.X) / (float)track.Width, 0f, 1f);
            switch (channel)
            {
                case 0: Hue = t * 359.5f; return true;
                case 1: Saturation = t; return true;
                default: Value = t; return true;
            }
        }

        public void NudgeChannel(int channel, float delta)
        {
            switch (channel)
            {
                case 0:
                    Hue = (Hue + delta * 360f) % 360f;
                    if (Hue < 0f) Hue += 360f;
                    break;
                case 1:
                    Saturation = Math.Clamp(Saturation + delta, 0f, 1f);
                    break;
                default:
                    Value = Math.Clamp(Value + delta, 0f, 1f);
                    break;
            }
        }

        public static void RgbToHsv(Color c, out float h, out float s, out float v)
        {
            float r = c.R / 255f;
            float g = c.G / 255f;
            float b = c.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float delta = max - min;

            v = max;
            s = max > 0.0001f ? delta / max : 0f;
            if (delta < 0.0001f)
            {
                h = 0f;
                return;
            }

            if (Math.Abs(max - r) < 0.0001f)
                h = 60f * (((g - b) / delta) % 6f);
            else if (Math.Abs(max - g) < 0.0001f)
                h = 60f * (((b - r) / delta) + 2f);
            else
                h = 60f * (((r - g) / delta) + 4f);

            if (h < 0f) h += 360f;
        }

        public static Color HsvToRgb(float h, float s, float v)
        {
            h = ((h % 360f) + 360f) % 360f;
            s = Math.Clamp(s, 0f, 1f);
            v = Math.Clamp(v, 0f, 1f);

            float c = v * s;
            float x = c * (1f - Math.Abs(((h / 60f) % 2f) - 1f));
            float m = v - c;

            float r, g, b;
            if (h < 60f) { r = c; g = x; b = 0f; }
            else if (h < 120f) { r = x; g = c; b = 0f; }
            else if (h < 180f) { r = 0f; g = c; b = x; }
            else if (h < 240f) { r = 0f; g = x; b = c; }
            else if (h < 300f) { r = x; g = 0f; b = c; }
            else { r = c; g = 0f; b = x; }

            return new Color(
                (byte)Math.Clamp((int)Math.Round((r + m) * 255f), 0, 255),
                (byte)Math.Clamp((int)Math.Round((g + m) * 255f), 0, 255),
                (byte)Math.Clamp((int)Math.Round((b + m) * 255f), 0, 255),
                (byte)255);
        }
    }

    private readonly List<(string Key, int ColX, Rectangle Prev, Rectangle Next, Rectangle ValRect)> _identitySelectors = new();
    private readonly List<HsbColorPickerWidget> _identityColorPickers = new();

    // Tab 1 (Clothing) controls
    private readonly List<(string Key, int ColX, Rectangle Prev, Rectangle Next, Rectangle ValRect)> _clothingSelectors = new();
    private readonly List<HsbColorPickerWidget> _clothingColorPickers = new();

    // Live drag & throttled sprite-baking state (0 VRAM leaks, 0 RenderTarget2D)
    private HsbColorPickerWidget? _activeDragPicker;
    private int _activeDragChannel = -1;
    private bool _previewRebuildPending;
    private double _previewRebuildCooldownMs;

    // Tab 2 (Personality) controls
    private Rectangle _persPrevBtn;
    private Rectangle _persNextBtn;
    private Rectangle _persValRect;
    private Rectangle _persDescRect;
    private Rectangle _careerBadgeBtn;
    private Rectangle _careerPrevBtn;
    private Rectangle _careerNextBtn;
    private Rectangle _careerValRect;
    private Rectangle _careerDescRect;
    private Rectangle _cavePrevBtn;
    private Rectangle _caveNextBtn;
    private Rectangle _caveValRect;
    private Rectangle _combatCheckHitRect;
    private Rectangle _combatBoxRect;
    private Rectangle _bdaySeasonPrevBtn;
    private Rectangle _bdaySeasonNextBtn;
    private Rectangle _bdaySeasonValRect;
    private Rectangle _bdayDayPrevBtn;
    private Rectangle _bdayDayNextBtn;
    private Rectangle _bdayDayValRect;

    // Bottom actions
    private Rectangle _confirmBtn;
    private Rectangle _cancelBtn;

    /// <summary>Mode 1: Create / Promote from vanilla toddler Child.</summary>
    public static GrownChildCreatorMenu CreateForPromotion(
        Farmer owner,
        Child vanillaChild,
        int slotIndex,
        Action<GrownChildProfile> onConfirmed,
        bool darkCinematicBackdrop = false)
    {
        bool isMale = vanillaChild.Gender == Gender.Male;
        GrownChildRegistryService.ComputeDeterministicBirthday(vanillaChild.daysOld.Value, out string season, out int day);

        var draft = new GrownChildProfile
        {
            ChildNpcId = GrownChildRegistryService.BuildDeterministicChildNpcId(owner.UniqueMultiplayerID, slotIndex),
            OwnerFarmerId = owner.UniqueMultiplayerID,
            SlotIndex = slotIndex,
            SourceChildName = vanillaChild.Name,
            DisplayName = string.IsNullOrWhiteSpace(vanillaChild.displayName) ? vanillaChild.Name : vanillaChild.displayName,
            ParentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(null, owner),
            BirthdaySeason = season,
            BirthdayDay = day,
            PersonalityArchetype = "Adventurous",
            CareerPath = GrownChildCareerRegistry.NormalizeCareerId(
                GrownChildLiveQaService.Instance.IsActive
                    ? GrownChildRegistryService.Instance.GetLiveQaState().PreferredCareer
                    : "Farmer"),
            CaveArchetype = "MinerArtisan",
            AllowCaveCombat = ModEntry.Config?.AllowGrownChildCaveCombat != false,
            Appearance = new GrownChildAppearance
            {
                IsMale = isMale,
                Pronouns = isMale ? "Male" : "Female",
                SkinIndex = vanillaChild.darkSkinned.Value ? 12 : 1,
                HairStyle = isMale ? 4 : 18,
                HairColorHex = "#5A3825",
                EyeColorHex = "#3A7D44",
                ShirtId = GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale),
                ShirtTintHex = isMale ? "#4A78B5" : "#C95D79",
                PantsId = "0",
                PantsColorHex = "#2E4F7A",
                AccessoryIndex = -1,
                ShoeColorIndex = 0,
                PortraitId = string.Empty
            }
        };

        return new GrownChildCreatorMenu(CreatorMode.CreateFromToddler, owner, draft, onConfirmed, darkCinematicBackdrop);
    }

    /// <summary>Mode 2: Edit an already promoted grown child profile.</summary>
    public static GrownChildCreatorMenu CreateForEditing(
        Farmer owner,
        GrownChildProfile existingProfile,
        Action<GrownChildProfile> onConfirmed)
    {
        var draft = existingProfile.Clone();
        if (string.IsNullOrWhiteSpace(draft.ParentTitle))
            draft.ParentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(draft, owner);
        return new GrownChildCreatorMenu(CreatorMode.EditExisting, owner, draft, onConfirmed, darkCinematicBackdrop: false);
    }

    /// <summary>Mode 3: QA Preview mode (works on any save even with 0 children).</summary>
    public static GrownChildCreatorMenu CreateForQaPreview(Farmer owner, Action<GrownChildProfile>? onConfirmed = null, bool darkCinematicBackdrop = false)
    {
        var draft = new GrownChildProfile
        {
            ChildNpcId = "VB_Child_QA_Preview",
            OwnerFarmerId = owner?.UniqueMultiplayerID ?? 0L,
            DisplayName = string.Empty,
            ParentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(null, owner),
            BirthdaySeason = "spring",
            BirthdayDay = 14,
            PersonalityArchetype = "Adventurous",
            CaveArchetype = "Vanguard",
            AllowCaveCombat = true,
            Appearance = new GrownChildAppearance
            {
                IsMale = false,
                Pronouns = "Female",
                SkinIndex = 1,
                HairStyle = 18,
                HairColorHex = "#5A3825",
                EyeColorHex = "#3A7D44",
                ShirtId = GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale: false),
                ShirtTintHex = "#C95D79",
                PantsId = "0",
                PantsColorHex = "#2E4F7A",
                AccessoryIndex = -1,
                ShoeColorIndex = 0,
                PortraitId = string.Empty
            }
        };
        return new GrownChildCreatorMenu(CreatorMode.QaPreview, owner ?? Game1.player, draft, onConfirmed ?? (_ => { }), darkCinematicBackdrop);
    }

    private GrownChildCreatorMenu(
        CreatorMode mode,
        Farmer owner,
        GrownChildProfile draft,
        Action<GrownChildProfile> onConfirmed,
        bool darkCinematicBackdrop = false)
    {
        _mode = mode;
        _owner = owner ?? Game1.player;
        _draft = draft.Clone();
        GrownChildRegistryService.NormalizeAppearanceGender(_draft.Appearance);
        _onConfirmed = onConfirmed;
        _darkCinematicBackdrop = darkCinematicBackdrop;

        if (_darkCinematicBackdrop)
        {
            int vw = Math.Max(640, Game1.uiViewport.Width);
            int vh = Math.Max(480, Game1.uiViewport.Height);
            var rng = new Random(8301);
            for (int i = 0; i < 22; i++)
            {
                _cinematicMotes.Add((
                    new Vector2(rng.Next(24, vw - 24), rng.Next(24, vh - 24)),
                    10f + (float)rng.NextDouble() * 14f,
                    3f + (float)rng.NextDouble() * 4f,
                    (float)(rng.NextDouble() * Math.PI * 2.0)));
            }
        }

        _skinCount = GrownChildSpriteBaker.GetSkinColorCount();
        _shoeCount = GrownChildSpriteBaker.GetShoeColorCount();
        _hairCount = GrownChildSpriteBaker.GetHairStyleCount();
        _accessoryCount = GrownChildSpriteBaker.GetAccessoryCount();
        _shirtIds = GrownChildSpriteBaker.GetAvailableShirtIds();
        _pantsIds = GrownChildSpriteBaker.GetAvailablePantsIds();

        InitTextBoxes();
        RecalculateLayout();
        RefreshSpriteAndPortraitPreview();
    }

    private void InitTextBoxes()
    {
        var tbTex = Game1.content.Load<Texture2D>("LooseSprites\\textBox");
        _nameBox = new TextBox(tbTex, null, Game1.smallFont, Game1.textColor)
        {
            Text = _draft.DisplayName ?? string.Empty,
            textLimit = 18
        };
        _parentTitleBox = new TextBox(tbTex, null, Game1.smallFont, Game1.textColor)
        {
            Text = _draft.ParentTitle ?? string.Empty,
            textLimit = 16
        };

        string resolvedSpouseTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(_draft, _owner, out var spouseNpc);
        _hasSpouse = spouseNpc != null && !string.IsNullOrWhiteSpace(resolvedSpouseTitle);
        _spouseDisplayName = spouseNpc?.displayName ?? string.Empty;
        if (_hasSpouse)
        {
            if (string.IsNullOrWhiteSpace(_draft.SpouseParentTitle))
                _draft.SpouseParentTitle = resolvedSpouseTitle;
            _spouseTitleBox = new TextBox(tbTex, null, Game1.smallFont, Game1.textColor)
            {
                Text = _draft.SpouseParentTitle ?? resolvedSpouseTitle,
                textLimit = 16
            };
        }
        else
        {
            _spouseTitleBox = null;
        }
    }

    private void RecalculateLayout()
    {
        int maxW = Math.Max(320, Game1.uiViewport.Width - 16);
        int maxH = Math.Max(320, Game1.uiViewport.Height - 16);
        width = Math.Min(1040, Math.Min(maxW, Math.Max(760, Game1.uiViewport.Width - 48)));
        height = Math.Min(700, Math.Min(maxH, Math.Max(580, Game1.uiViewport.Height - 28)));
        xPositionOnScreen = Math.Max(8, (Game1.uiViewport.Width - width) / 2);
        yPositionOnScreen = Math.Max(8, (Game1.uiViewport.Height - height) / 2);

        initializeUpperRightCloseButton();

        int pad = width < 820 ? 18 : 24;
        int topY = yPositionOnScreen + 80;
        int bottomY = yPositionOnScreen + height - 62;
        int bodyH = Math.Max(220, bottomY - topY - 10);

        int leftW = Math.Clamp((int)(width * 0.28f), 268, 296);
        int rightW = Math.Max(380, width - (pad * 3) - leftW);

        _leftPanelRect = new Rectangle(xPositionOnScreen + pad, topY, leftW, bodyH);
        _rightPanelRect = new Rectangle(_leftPanelRect.Right + pad, topY, rightW, bodyH);

        // ── Left Stage Panel (always shows Sprite + Portrait + Quick Career Badge on every tab) ─
        const int arrowW = 42;
        const int arrowH = 38;
        bool compactLeft = bodyH < 430;
        int leftBtnH = compactLeft ? 44 : 48;
        int stageW = Math.Min(140, Math.Max(100, _leftPanelRect.Width - arrowW * 2 - 24));
        int stageH = Math.Min(144, Math.Max(76, bodyH - (compactLeft ? 268 : 292)));
        _spriteStageRect = new Rectangle(_leftPanelRect.X + (_leftPanelRect.Width - stageW) / 2, _leftPanelRect.Y + 12, stageW, stageH);

        _rotLeftBtn = new Rectangle(_spriteStageRect.Left - arrowW - 4, _spriteStageRect.Y + (stageH - arrowH) / 2, arrowW, arrowH);
        _rotRightBtn = new Rectangle(_spriteStageRect.Right + 4, _spriteStageRect.Y + (stageH - arrowH) / 2, arrowW, arrowH);

        int btnRowY = _spriteStageRect.Bottom + 8;
        int halfW = (_leftPanelRect.Width - 28) / 2;
        _walkToggleBtn = new Rectangle(_leftPanelRect.X + 10, btnRowY, halfW, leftBtnH);
        _randomBtn = new Rectangle(_walkToggleBtn.Right + 8, btnRowY, halfW, leftBtnH);

        // Reserve bottom space for Portrait button + Career badge pill
        int badgeH = compactLeft ? 44 : 48;
        _careerBadgeBtn = new Rectangle(_leftPanelRect.X + 12, _leftPanelRect.Bottom - badgeH - 10, _leftPanelRect.Width - 24, badgeH);
        _selectPortraitBtn = new Rectangle(_leftPanelRect.X + 12, _careerBadgeBtn.Y - leftBtnH - 8, _leftPanelRect.Width - 24, leftBtnH);

        int availPortraitH = Math.Max(56, _selectPortraitBtn.Y - _walkToggleBtn.Bottom - 16);
        int pThumbSize = Math.Clamp(availPortraitH, 56, 88);
        _portraitThumbRect = new Rectangle(
            _leftPanelRect.X + (_leftPanelRect.Width - pThumbSize) / 2,
            _walkToggleBtn.Bottom + Math.Max(6, (_selectPortraitBtn.Y - _walkToggleBtn.Bottom - pThumbSize) / 2),
            pThumbSize,
            pThumbSize);

        // ── Right Panel: 3 Spacious Native Tabs ──────────────────────────────
        int tabGap = 8;
        int tabW = (_rightPanelRect.Width - tabGap * 2) / 3;
        int tabH = 52;
        _tabIdentityBtn = new Rectangle(_rightPanelRect.X, _rightPanelRect.Y, tabW, tabH);
        _tabClothingBtn = new Rectangle(_tabIdentityBtn.Right + tabGap, _rightPanelRect.Y, tabW, tabH);
        _tabPersonalityBtn = new Rectangle(_tabClothingBtn.Right + tabGap, _rightPanelRect.Y, _rightPanelRect.Width - tabW * 2 - tabGap * 2, tabH);

        _rightBodyRect = new Rectangle(_rightPanelRect.X, _tabIdentityBtn.Bottom + 4, _rightPanelRect.Width, Math.Max(160, _rightPanelRect.Height - tabH - 4));

        int rPad = 20;
        int rx = _rightBodyRect.X + rPad;
        int rInnerW = _rightBodyRect.Width - rPad * 2;
        int bodyTop = _rightBodyRect.Y + 18;

        // ── TAB 0: IDENTITY (5-6 rows; compact spacing on 720p/Android when married -> 0 overlaps) ─
        bool compactMarriedTab0 = _hasSpouse && _spouseTitleBox != null && _rightBodyRect.Height < 445;
        bool ultraCompactMarried = compactMarriedTab0 && _rightBodyRect.Height < 385;
        _tab0LabelOffsetY = ultraCompactMarried ? 24 : (compactMarriedTab0 ? 26 : 30);
        int tab0Top = ultraCompactMarried ? (_rightBodyRect.Y + 4) : (compactMarriedTab0 ? (_rightBodyRect.Y + 8) : bodyTop);
        int boxH = compactMarriedTab0 ? 44 : 48;
        int qBtnH = compactMarriedTab0 ? 44 : 52;

        // Row 1: Name + Dice Randomizer + Body/Gender
        int nameGroupW = Math.Clamp((int)(rInnerW * 0.48f), 208, 286);
        int diceSize = boxH;
        int nameBoxW = Math.Max(148, nameGroupW - diceSize - 6);
        _nameBox.X = rx;
        _nameBox.Y = tab0Top + _tab0LabelOffsetY;
        _nameBox.Width = nameBoxW;
        _nameBox.Height = boxH;
        _nameDiceBtn = new Rectangle(_nameBox.X + nameBoxW + 6, _nameBox.Y, diceSize, diceSize);

        int genderX = _nameDiceBtn.Right + 16;
        int genderW = Math.Max(156, rInnerW - nameGroupW - 16);
        _genderPrevBtn = new Rectangle(genderX, _nameBox.Y + 3, arrowW, arrowH);
        _genderNextBtn = new Rectangle(genderX + genderW - arrowW, _nameBox.Y + 3, arrowW, arrowH);
        _genderValueRect = new Rectangle(_genderPrevBtn.Right + 4, _nameBox.Y, Math.Max(60, genderW - arrowW * 2 - 8), boxH - 2);

        // Row 2: ParentTitle + 3 preset buttons (Dad / Mom / My Name)
        int pRowLabelY = _nameBox.Y + (ultraCompactMarried ? 46 : (compactMarriedTab0 ? 50 : 60));
        int pRowCtrlY = pRowLabelY + _tab0LabelOffsetY;
        int pBoxW = Math.Clamp((int)(rInnerW * 0.34f), 150, 210);
        _parentTitleBox.X = rx;
        _parentTitleBox.Y = pRowCtrlY;
        _parentTitleBox.Width = pBoxW;
        _parentTitleBox.Height = boxH;

        int qStartX = rx + pBoxW + 10;
        int qAvail = Math.Max(180, rInnerW - pBoxW - 10);
        int qGap = 6;
        int qBtnW = Math.Max(58, (qAvail - qGap * 2) / 3);
        int qBtnOffsetY = compactMarriedTab0 ? 0 : -2;
        _parentDadBtn = new Rectangle(qStartX, pRowCtrlY + qBtnOffsetY, qBtnW, qBtnH);
        _parentMomBtn = new Rectangle(_parentDadBtn.Right + qGap, pRowCtrlY + qBtnOffsetY, qBtnW, qBtnH);
        _parentMyNameBtn = new Rectangle(_parentMomBtn.Right + qGap, pRowCtrlY + qBtnOffsetY, Math.Max(64, qAvail - qBtnW * 2 - qGap * 2), qBtnH);

        // Row 3: Skin Tone + Hair Style (2 roomy columns)
        _identitySelectors.Clear();
        int idSelY = pRowCtrlY + (ultraCompactMarried ? 46 : (compactMarriedTab0 ? 50 : 66));
        int colGap = 20;
        int colW = (rInnerW - colGap) / 2;
        int valW = 68;
        AddSelectorRow(_identitySelectors, "skin", rx, idSelY, colW, arrowW, arrowH, valW);
        AddSelectorRow(_identitySelectors, "hair", rx + colW + colGap, idSelY, colW, arrowW, arrowH, valW);

        // Rows 4: Hair Color + Eye Color side-by-side continuous HSB ColorPickers (strictly above _spouseTitleBox even at 480p!)
        _identityColorPickers.Clear();
        int idColStartY = idSelY + (ultraCompactMarried ? 40 : (compactMarriedTab0 ? 44 : 50));
        int spCtrlY = 0;
        int availColorH;
        if (_hasSpouse && _spouseTitleBox != null)
        {
            spCtrlY = _rightBodyRect.Bottom - boxH - 6;
            int spLabelTop = spCtrlY - _tab0LabelOffsetY - (ultraCompactMarried ? 4 : 8);
            availColorH = spLabelTop - idColStartY;
        }
        else
        {
            availColorH = (_rightBodyRect.Bottom - 16) - idColStartY;
        }
        int minPickerH = (_hasSpouse && _spouseTitleBox != null && availColorH < 58) ? 48 : 58;
        int idPickerH = Math.Clamp(availColorH, minPickerH, 114);
        AddHsbPicker(_identityColorPickers, "hair_color", new Rectangle(rx, idColStartY, colW, idPickerH), compact: true);
        AddHsbPicker(_identityColorPickers, "eye_color", new Rectangle(rx + colW + colGap, idColStartY, colW, idPickerH), compact: true);

        // Row 5 (when married): SpouseParentTitle + 3 quick preset buttons (strictly below HSB pickers)
        if (_hasSpouse && _spouseTitleBox != null)
        {
            int colorBottom = idColStartY + idPickerH;
            int minSpCtrlY = colorBottom + _tab0LabelOffsetY + (ultraCompactMarried ? 2 : 6);
            int maxSpCtrlY = Math.Max(minSpCtrlY, _rightBodyRect.Bottom - boxH - 4);
            int finalSpCtrlY = Math.Clamp(Math.Min(spCtrlY, colorBottom + _tab0LabelOffsetY + 10), minSpCtrlY, maxSpCtrlY);
            _spouseTitleBox.X = rx;
            _spouseTitleBox.Y = finalSpCtrlY;
            _spouseTitleBox.Width = pBoxW;
            _spouseTitleBox.Height = boxH;

            _spouseDadBtn = new Rectangle(qStartX, finalSpCtrlY + qBtnOffsetY, qBtnW, qBtnH);
            _spouseMomBtn = new Rectangle(_spouseDadBtn.Right + qGap, finalSpCtrlY + qBtnOffsetY, qBtnW, qBtnH);
            _spouseNameBtn = new Rectangle(_spouseMomBtn.Right + qGap, finalSpCtrlY + qBtnOffsetY, Math.Max(64, qAvail - qBtnW * 2 - qGap * 2), qBtnH);
        }
        else
        {
            _spouseDadBtn = Rectangle.Empty;
            _spouseMomBtn = Rectangle.Empty;
            _spouseNameBtn = Rectangle.Empty;
        }

        // ── TAB 1: CLOTHING (Spacious Selectors + Full-Width Continuous HSB Pickers) ──
        _clothingSelectors.Clear();
        _clothingColorPickers.Clear();
        bool compactTab1 = _rightBodyRect.Height < 420;
        int clRow1Y = _rightBodyRect.Y + (compactTab1 ? 10 : 18);
        AddSelectorRow(_clothingSelectors, "shirt", rx, clRow1Y, colW, arrowW, arrowH, valW);
        AddSelectorRow(_clothingSelectors, "pants", rx + colW + colGap, clRow1Y, colW, arrowW, arrowH, valW);

        int clFooterY = _rightBodyRect.Bottom - arrowH - (compactTab1 ? 10 : 18);
        int clPickersTop = clRow1Y + arrowH + (compactTab1 ? 10 : 16);
        int clPickerGap = compactTab1 ? 8 : 14;
        int clPickersAvailH = Math.Max(124, clFooterY - clPickersTop - (compactTab1 ? 8 : 14));
        int clPickerH = Math.Clamp((clPickersAvailH - clPickerGap) / 2, 58, 128);

        Rectangle shirtPickerRect = new(rx, clPickersTop, rInnerW, clPickerH);
        Rectangle pantsPickerRect = new(rx, shirtPickerRect.Bottom + clPickerGap, rInnerW, clPickerH);
        AddHsbPicker(_clothingColorPickers, "shirt_color", shirtPickerRect, compact: false);
        AddHsbPicker(_clothingColorPickers, "pants_color", pantsPickerRect, compact: false);

        AddSelectorRow(_clothingSelectors, "shoes", rx, clFooterY, colW, arrowW, arrowH, valW);
        AddSelectorRow(_clothingSelectors, "accessory", rx + colW + colGap, clFooterY, colW, arrowW, arrowH, valW);

        // ── TAB 2: PERSONALITY, CAREER & ADVENTURE (generous 2-line 1.0f desc boxes, compact gaps) ─
        int availTab2H = Math.Max(220, _rightBodyRect.Bottom - 8 - (_rightBodyRect.Y + 12));
        bool normalTab2 = height >= 600 && availTab2H >= 380;
        bool tightTab2 = availTab2H < 345;
        int py = _rightBodyRect.Y + (tightTab2 ? 8 : 12);
        int pLabelW = Math.Clamp((int)(rInnerW * 0.34f), 160, 200);
        int ctrlX = rx + pLabelW;
        int ctrlW = Math.Max(200, rInnerW - pLabelW);
        int tab2Gap = tightTab2 ? 4 : 6;
        int tab2RowStep = tightTab2 ? 38 : (normalTab2 ? 44 : 40);
        int descOffsetY = tightTab2 ? 38 : 40;
        int persDescH = normalTab2 ? 72 : (tightTab2 ? 58 : 64);
        int careerDescH = normalTab2 ? 70 : (tightTab2 ? 58 : 62);

        _persPrevBtn = new Rectangle(ctrlX, py, arrowW, arrowH);
        _persNextBtn = new Rectangle(ctrlX + ctrlW - arrowW, py, arrowW, arrowH);
        _persValRect = new Rectangle(_persPrevBtn.Right + 6, py - 2, Math.Max(80, ctrlW - arrowW * 2 - 12), 42);
        _persDescRect = new Rectangle(rx, py + descOffsetY, rInnerW, persDescH);

        int careerY = _persDescRect.Bottom + tab2Gap;
        _careerPrevBtn = new Rectangle(ctrlX, careerY, arrowW, arrowH);
        _careerNextBtn = new Rectangle(ctrlX + ctrlW - arrowW, careerY, arrowW, arrowH);
        _careerValRect = new Rectangle(_careerPrevBtn.Right + 6, careerY - 2, Math.Max(80, ctrlW - arrowW * 2 - 12), 42);
        _careerDescRect = new Rectangle(rx, careerY + descOffsetY, rInnerW, careerDescH);

        int caveY = _careerDescRect.Bottom + tab2Gap;
        _cavePrevBtn = new Rectangle(ctrlX, caveY, arrowW, arrowH);
        _caveNextBtn = new Rectangle(ctrlX + ctrlW - arrowW, caveY, arrowW, arrowH);
        _caveValRect = new Rectangle(_cavePrevBtn.Right + 6, caveY - 2, Math.Max(80, ctrlW - arrowW * 2 - 12), 42);

        int combatY = caveY + tab2RowStep;
        _combatBoxRect = new Rectangle(rx, combatY + 2, 36, 36);
        _combatCheckHitRect = new Rectangle(rx, combatY, rInnerW, 42);

        int bdayY = Math.Min(_rightBodyRect.Bottom - arrowH - 6, combatY + tab2RowStep);
        int bdayGap = 14;
        int seasonW = Math.Max(140, (int)((ctrlW - bdayGap) * 0.60f));
        int dayW = Math.Max(112, ctrlW - bdayGap - seasonW);
        _bdaySeasonPrevBtn = new Rectangle(ctrlX, bdayY, arrowW, arrowH);
        _bdaySeasonNextBtn = new Rectangle(ctrlX + seasonW - arrowW, bdayY, arrowW, arrowH);
        _bdaySeasonValRect = new Rectangle(_bdaySeasonPrevBtn.Right + 4, bdayY - 2, Math.Max(52, seasonW - arrowW * 2 - 8), 42);

        int dayX = ctrlX + seasonW + bdayGap;
        _bdayDayPrevBtn = new Rectangle(dayX, bdayY, arrowW, arrowH);
        _bdayDayNextBtn = new Rectangle(dayX + dayW - arrowW, bdayY, arrowW, arrowH);
        _bdayDayValRect = new Rectangle(_bdayDayPrevBtn.Right + 4, bdayY - 2, Math.Max(28, dayW - arrowW * 2 - 8), 42);

        // ── Bottom Bar (52px crisp buttons) ──────────────────────────────────
        string confirmLabel = _mode == CreatorMode.QaPreview
            ? I18n.Get("grown_child.creator.close_preview")
            : I18n.Get("grown_child.creator.confirm");
        int confirmW = Math.Clamp((int)Game1.smallFont.MeasureString(confirmLabel).X + 44, 176, 280);
        int cancelW = Math.Clamp((int)Game1.smallFont.MeasureString(I18n.Get("grown_child.creator.cancel")).X + 44, 136, 190);
        _confirmBtn = new Rectangle(xPositionOnScreen + width - pad - confirmW, bottomY, confirmW, 52);
        _cancelBtn = _mode == CreatorMode.QaPreview
            ? Rectangle.Empty
            : new Rectangle(_confirmBtn.X - cancelW - 14, bottomY, cancelW, 52);

        BuildGamepadComponents();
    }

    private static void AddSelectorRow(
        List<(string Key, int ColX, Rectangle Prev, Rectangle Next, Rectangle ValRect)> list,
        string key,
        int colX,
        int y,
        int colW,
        int arrowW,
        int arrowH,
        int valW)
    {
        Rectangle next = new Rectangle(colX + colW - arrowW, y, arrowW, arrowH);
        Rectangle val = new Rectangle(next.Left - valW - 2, y, valW, arrowH);
        Rectangle prev = new Rectangle(val.Left - arrowW - 2, y, arrowW, arrowH);
        list.Add((key, colX, prev, next, val));
    }

    private void AddHsbPicker(List<HsbColorPickerWidget> list, string key, Rectangle bounds, bool compact)
    {
        var widget = new HsbColorPickerWidget
        {
            Key = key,
            Bounds = bounds,
            Compact = compact
        };
        widget.SetFromColor(GrownChildAppearance.ParseHexColor(GetColorHexForKey(key), Color.White));

        int padX = compact ? 10 : 14;
        int headerH = compact ? 28 : 34;
        int barTop = bounds.Y + headerH + 6;
        int barAreaH = Math.Max(36, bounds.Bottom - barTop - (compact ? 6 : 8));
        int barH = Math.Clamp((barAreaH - 8) / 3, 10, 17);
        int barStep = Math.Max(barH + 3, barAreaH / 3);

        if (compact)
        {
            int swSize = Math.Clamp(headerH - 8, 16, 20);
            widget.SwatchRect = new Rectangle(bounds.Right - padX - swSize, bounds.Y + 6, swSize, swSize);
            widget.LabelX = bounds.X + padX;
            widget.LabelY = bounds.Y + 6;
            widget.LabelMaxW = Math.Max(80f, widget.SwatchRect.X - widget.LabelX - 8f);

            int chanLblW = 24;
            int trackX = bounds.X + padX + chanLblW;
            int trackW = Math.Max(80, bounds.Right - padX - trackX);
            widget.HueTrack = new Rectangle(trackX, barTop, trackW, barH);
            widget.SatTrack = new Rectangle(trackX, barTop + barStep, trackW, barH);
            widget.ValTrack = new Rectangle(trackX, barTop + barStep * 2, trackW, barH);
        }
        else
        {
            int swSize = Math.Clamp(barAreaH - 6, 36, 56);
            widget.SwatchRect = new Rectangle(bounds.X + padX, barTop + Math.Max(0, (barAreaH - swSize) / 2), swSize, swSize);
            widget.LabelX = bounds.X + padX;
            widget.LabelY = bounds.Y + 6;
            widget.LabelMaxW = Math.Max(140f, bounds.Width * 0.45f);

            int chanLblW = 76;
            int trackX = widget.SwatchRect.Right + 14 + chanLblW;
            int trackW = Math.Max(140, bounds.Right - padX - trackX);
            widget.HueTrack = new Rectangle(trackX, barTop + 2, trackW, barH);
            widget.SatTrack = new Rectangle(trackX, barTop + 2 + barStep, trackW, barH);
            widget.ValTrack = new Rectangle(trackX, barTop + 2 + barStep * 2, trackW, barH);
        }

        list.Add(widget);
    }

    private void SyncAllHsbPickersFromDraft()
    {
        foreach (var w in _identityColorPickers)
            w.SetFromColor(GrownChildAppearance.ParseHexColor(GetColorHexForKey(w.Key), Color.White));
        foreach (var w in _clothingColorPickers)
            w.SetFromColor(GrownChildAppearance.ParseHexColor(GetColorHexForKey(w.Key), Color.White));
    }

    private void BuildGamepadComponents()
    {
        string? prevSnapName = currentlySnappedComponent?.name;
        allClickableComponents = new List<ClickableComponent>();
        int cid = 5000;
        void AddComp(Rectangle r, string name)
        {
            if (r == Rectangle.Empty || r.Width <= 0 || r.Height <= 0)
                return;
            allClickableComponents.Add(new ClickableComponent(r, name)
            {
                myID = cid++,
                upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                rightNeighborID = ClickableComponent.SNAP_AUTOMATIC
            });
        }

        AddComp(_rotLeftBtn, "rotL");
        AddComp(_rotRightBtn, "rotR");
        AddComp(_walkToggleBtn, "walk");
        AddComp(_randomBtn, "rand");
        AddComp(_selectPortraitBtn, "pickPortrait");
        AddComp(_careerBadgeBtn, "careerBadge");
        AddComp(_tabIdentityBtn, "tabIdentity");
        AddComp(_tabClothingBtn, "tabClothing");
        AddComp(_tabPersonalityBtn, "tabPersonality");

        if (_activeTab == 0)
        {
            AddComp(new Rectangle(_nameBox.X, _nameBox.Y, _nameBox.Width, _nameBox.Height), "nameBox");
            AddComp(_nameDiceBtn, "nameDice");
            AddComp(_genderPrevBtn, "genPrev");
            AddComp(_genderNextBtn, "genNext");
            AddComp(new Rectangle(_parentTitleBox.X, _parentTitleBox.Y, _parentTitleBox.Width, _parentTitleBox.Height), "parentBox");
            AddComp(_parentDadBtn, "dad");
            AddComp(_parentMomBtn, "mom");
            AddComp(_parentMyNameBtn, "myName");
            foreach (var (key, _, prev, next, _) in _identitySelectors)
            {
                AddComp(prev, $"selPrev_{key}");
                AddComp(next, $"selNext_{key}");
            }
            foreach (var w in _identityColorPickers)
            {
                AddComp(w.HueTrack, $"hsb_{w.Key}_0");
                AddComp(w.SatTrack, $"hsb_{w.Key}_1");
                AddComp(w.ValTrack, $"hsb_{w.Key}_2");
            }
            if (_hasSpouse && _spouseTitleBox != null)
            {
                AddComp(new Rectangle(_spouseTitleBox.X, _spouseTitleBox.Y, _spouseTitleBox.Width, _spouseTitleBox.Height), "spouseBox");
                AddComp(_spouseDadBtn, "spouseDad");
                AddComp(_spouseMomBtn, "spouseMom");
                AddComp(_spouseNameBtn, "spouseName");
            }
        }
        else if (_activeTab == 1)
        {
            foreach (var (key, _, prev, next, _) in _clothingSelectors)
            {
                AddComp(prev, $"selPrev_{key}");
                AddComp(next, $"selNext_{key}");
            }
            foreach (var w in _clothingColorPickers)
            {
                AddComp(w.HueTrack, $"hsb_{w.Key}_0");
                AddComp(w.SatTrack, $"hsb_{w.Key}_1");
                AddComp(w.ValTrack, $"hsb_{w.Key}_2");
            }
        }
        else
        {
            AddComp(_persPrevBtn, "persPrev");
            AddComp(_persNextBtn, "persNext");
            AddComp(_careerPrevBtn, "careerPrev");
            AddComp(_careerNextBtn, "careerNext");
            AddComp(_cavePrevBtn, "cavePrev");
            AddComp(_caveNextBtn, "caveNext");
            AddComp(_combatCheckHitRect, "combatToggle");
            AddComp(_bdaySeasonPrevBtn, "bdaySPrev");
            AddComp(_bdaySeasonNextBtn, "bdaySNext");
            AddComp(_bdayDayPrevBtn, "bdayDPrev");
            AddComp(_bdayDayNextBtn, "bdayDNext");
        }

        AddComp(_cancelBtn, "cancel");
        AddComp(_confirmBtn, "confirm");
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

    private void ReleaseTextBoxes()
    {
        _nameBox.Selected = false;
        _parentTitleBox.Selected = false;
        if (_spouseTitleBox != null)
            _spouseTitleBox.Selected = false;
        try
        {
            if (Game1.keyboardDispatcher != null
                && (ReferenceEquals(Game1.keyboardDispatcher.Subscriber, _nameBox)
                    || ReferenceEquals(Game1.keyboardDispatcher.Subscriber, _parentTitleBox)
                    || (_spouseTitleBox != null && ReferenceEquals(Game1.keyboardDispatcher.Subscriber, _spouseTitleBox))))
            {
                Game1.keyboardDispatcher.Subscriber = null;
            }
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("Creator", swallowedEx); }
    }

    private void DisposePreviews()
    {
        try { _previewSpriteTex?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Creator", swallowedEx); }
        _previewSpriteTex = null;
        try { _previewPortraitTex?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Creator", swallowedEx); }
        _previewPortraitTex = null;
    }

    private void RefreshSpriteAndPortraitPreview()
    {
        try { _previewSpriteTex?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Creator", swallowedEx); }
        _previewSpriteTex = GrownChildSpriteBaker.Instance.CreatePreviewTexture(_draft.Appearance, _draft.ChildNpcId);

        bool needsPortraitRefresh = !GrownChildPortraitBankService.Instance.TryGetEntry(_draft.Appearance.PortraitId, out _)
            || _previewPortraitTex == null
            || _previewPortraitTex.IsDisposed;
        if (needsPortraitRefresh)
        {
            RefreshPortraitPreviewOnly();
        }
    }

    private void RefreshPortraitPreviewOnly()
    {
        try { _previewPortraitTex?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Creator", swallowedEx); }
        _previewPortraitTex = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(_draft);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        RecalculateLayout();
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (_darkCinematicBackdrop)
            _cinematicElapsedSec += time.ElapsedGameTime.TotalSeconds;
        // Never call TextBox.Update() per frame — SDV's TextBox.Update() checks mouse hover and unfocuses on 1px move!

        // Release stuck HSB slider drag if left mouse button was released outside the window
        if (_activeDragPicker != null && Game1.input.GetMouseState().LeftButton == ButtonState.Released)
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

        if (_previewRebuildPending)
        {
            _previewRebuildCooldownMs -= time.ElapsedGameTime.TotalMilliseconds;
            if (_previewRebuildCooldownMs <= 0.0)
            {
                _previewRebuildPending = false;
                _previewRebuildCooldownMs = 45.0;
                RefreshSpriteAndPortraitPreview();
            }
        }

        if (_isWalkingPreview)
        {
            _walkAnimTimerMs += time.ElapsedGameTime.TotalMilliseconds;
            if (_walkAnimTimerMs >= 210.0)
            {
                _walkAnimTimerMs = 0;
                _walkAnimStep = (_walkAnimStep + 1) % 4;
            }
        }
        else
        {
            _walkAnimStep = 0;
        }
    }

    private void SyncTextBoxesToDraft()
    {
        _draft.DisplayName = (_nameBox.Text ?? string.Empty).Trim();
        _draft.ParentTitle = (_parentTitleBox.Text ?? string.Empty).Trim();
        if (_hasSpouse && _spouseTitleBox != null)
            _draft.SpouseParentTitle = (_spouseTitleBox.Text ?? string.Empty).Trim();
    }

    protected override void cleanupBeforeExit()
    {
        _activeDragPicker = null;
        _activeDragChannel = -1;
        ReleaseTextBoxes();
        if (!_suppressDisposeForSubmenu)
        {
            DisposePreviews();
            Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
        }
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        _suppressDisposeForSubmenu = false;
        _activeDragPicker = null;
        _activeDragChannel = -1;
        ReleaseTextBoxes();
        DisposePreviews();
        Execution.NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
        base.emergencyShutDown();
    }

    private string GetSelectorCounterText(string key) => key switch
    {
        "skin" => $"{_draft.Appearance.SkinIndex + 1}/{_skinCount}",
        "hair" => $"{_draft.Appearance.HairStyle + 1}/{_hairCount}",
        "shirt" => $"{Math.Max(0, _shirtIds.IndexOf(_draft.Appearance.ShirtId)) + 1}/{_shirtIds.Count}",
        "pants" => $"{Math.Max(0, _pantsIds.IndexOf(_draft.Appearance.PantsId)) + 1}/{_pantsIds.Count}",
        "shoes" => $"{_draft.Appearance.ShoeColorIndex + 1}/{_shoeCount}",
        "accessory" => _draft.Appearance.AccessoryIndex < 0
            ? I18n.Get("grown_child.creator.none")
            : $"{_draft.Appearance.AccessoryIndex + 1}/{_accessoryCount}",
        _ => ""
    };

    private string GetColorHexForKey(string key) => key switch
    {
        "hair_color" => _draft.Appearance.HairColorHex,
        "eye_color" => _draft.Appearance.EyeColorHex,
        "shirt_color" => _draft.Appearance.ShirtTintHex,
        "pants_color" => _draft.Appearance.PantsColorHex,
        _ => "#FFFFFF"
    };

    private void SetColorHexForKey(string key, string hex)
    {
        switch (key)
        {
            case "hair_color": _draft.Appearance.HairColorHex = hex; break;
            case "eye_color": _draft.Appearance.EyeColorHex = hex; break;
            case "shirt_color":
                _draft.Appearance.ShirtTintHex = hex;
                // v8.9.6 If the player actively picks a shirt color while on a fixed non-dyeable shirt,
                // seamlessly switch to the clean dyeable pullover so their chosen color is immediately visible!
                if (!GrownChildSpriteBaker.IsShirtDyeable(_draft.Appearance.ShirtId))
                {
                    _draft.Appearance.ShirtId = GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(_draft.Appearance.IsMale);
                }
                break;
            case "pants_color": _draft.Appearance.PantsColorHex = hex; break;
        }
    }

    private static string GetGenderLabel(string? pronouns) => (pronouns ?? string.Empty).ToLowerInvariant() switch
    {
        "male" => I18n.Get("grown_child.portraits.filter.male"),
        "neutral" => I18n.Get("grown_child.portraits.filter.neutral"),
        _ => I18n.Get("grown_child.portraits.filter.female")
    };

    private static int Wrap(int val, int count)
    {
        if (count <= 0) return 0;
        int m = val % count;
        return m < 0 ? m + count : m;
    }
}
