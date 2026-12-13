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

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.6.0 Heartfelt atmospheric Thank-You cutscene when a grown child steps out of their newly built cottage
/// and walks over to thank Mom/Dad for giving them their first home.
/// Clean 1.0f typography, happy 64x64 portrait with strict Dispose(), 0 RenderTarget2D, 0 Game1.ticks, 0 Harmony patches.
/// </summary>
public sealed class GrownChildCottageThankYouMenu : IClickableMenu
{
    private readonly Farmer _owner;
    private readonly GrownChildProfile _profile;
    private readonly Action? _onClosed;
    private readonly string[] _beats;
    private readonly string _headerText;
    private readonly List<(Vector2 Pos, float Speed, float Size, float Phase)> _motes = new();

    private Texture2D? _portraitTex;
    private double _elapsedSec;
    private double _beatElapsedSec;
    private int _beatIndex;
    private float _fadeAlpha;
    private bool _beatFullyRevealed;
    private bool _closing;
    private bool _closedNotified;

    private const double FadeDurationSec = 0.75;
    private const double CharsPerSecond = 38.0;

    public GrownChildCottageThankYouMenu(Farmer owner, GrownChildProfile profile, Action? onClosed = null)
        : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height, showUpperRightCloseButton: false)
    {
        _owner = owner ?? Game1.player;
        _profile = profile ?? new GrownChildProfile();
        _onClosed = onClosed;

        _portraitTex = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(_profile);

        string childName = string.IsNullOrWhiteSpace(_profile.DisplayName) ? I18n.Get("grown_child.creator.default_name") : _profile.DisplayName;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(_profile, _owner);
        string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(_profile, _owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName
        };

        string suffix = hasSpouse ? "spouse" : "solo";
        _headerText = childName;
        _beats = new[]
        {
            I18n.Get($"grown_child.thank_you_cutscene.beat1_{suffix}", tokens),
            I18n.Get($"grown_child.thank_you_cutscene.beat2_{suffix}", tokens),
            I18n.Get($"grown_child.thank_you_cutscene.beat3_{suffix}", tokens)
        };

        int vw = Math.Max(640, Game1.uiViewport.Width);
        int vh = Math.Max(480, Game1.uiViewport.Height);
        var rng = new Random(8601);
        for (int i = 0; i < 20; i++)
        {
            _motes.Add((
                new Vector2(rng.Next(24, vw - 24), rng.Next(24, vh - 24)),
                9f + (float)rng.NextDouble() * 13f,
                3f + (float)rng.NextDouble() * 4f,
                (float)(rng.NextDouble() * Math.PI * 2.0)));
        }

        try { Game1.playSound("getNewSpecialItem"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("CottageThanks", swallowedEx); }
    }

    private void DisposePortrait()
    {
        try { _portraitTex?.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("CottageThanks", swallowedEx); }
        _portraitTex = null;
    }

    protected override void cleanupBeforeExit()
    {
        _closing = true;
        DisposePortrait();
        if (!_closedNotified)
        {
            _closedNotified = true;
            if (Context.IsWorldReady)
            {
                try { _onClosed?.Invoke(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("CottageThanks", swallowedEx); }
            }
        }
        base.cleanupBeforeExit();
        NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void emergencyShutDown()
    {
        _closing = true;
        DisposePortrait();
        if (!_closedNotified)
        {
            _closedNotified = true;
            if (Context.IsWorldReady)
            {
                try { _onClosed?.Invoke(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("CottageThanks", swallowedEx); }
            }
        }
        base.emergencyShutDown();
        NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        width = Game1.uiViewport.Width;
        height = Game1.uiViewport.Height;
    }

    public override void update(GameTime time)
    {
        base.update(time);
        double dt = Math.Clamp(time.ElapsedGameTime.TotalSeconds, 0.0, 0.1);
        _elapsedSec += dt;

        if (_fadeAlpha < 0.88f)
        {
            _fadeAlpha = Math.Min(0.88f, (float)(_elapsedSec / FadeDurationSec) * 0.88f);
            return;
        }

        _beatElapsedSec += dt;
        string full = _beats[Math.Clamp(_beatIndex, 0, _beats.Length - 1)];
        int visibleChars = (int)(_beatElapsedSec * CharsPerSecond);
        if (visibleChars >= full.Length)
            _beatFullyRevealed = true;
    }

    private void AdvanceOrClose()
    {
        if (_closing)
            return;

        if (_fadeAlpha < 0.75f)
        {
            _fadeAlpha = 0.88f;
            return;
        }

        if (!_beatFullyRevealed)
        {
            _beatFullyRevealed = true;
            _beatElapsedSec = 999.0;
            return;
        }

        if (_beatIndex < _beats.Length - 1)
        {
            _beatIndex++;
            _beatElapsedSec = 0.0;
            _beatFullyRevealed = false;
            try { Game1.playSound(_beatIndex == 1 ? "dwop" : "yoba"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("CottageThanks", swallowedEx); }
            return;
        }

        _closing = true;
        Game1.playSound("bigDeSelect");
        exitThisMenuNoSound();
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        AdvanceOrClose();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_closing)
            return;
        if (key == Keys.Escape)
        {
            _closing = true;
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }
        if (key is Keys.Enter or Keys.Space or Keys.E)
        {
            AdvanceOrClose();
        }
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (_closing)
            return;
        if (b is Buttons.A or Buttons.X)
        {
            AdvanceOrClose();
        }
        else if (b == Buttons.B)
        {
            _closing = true;
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
        }
    }

    public override void draw(SpriteBatch b)
    {
        int vw = Game1.uiViewport.Width;
        int vh = Game1.uiViewport.Height;

        // Warm starry dusk backdrop
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, vw, vh), new Color(16, 12, 22) * _fadeAlpha);

        float moteOpacity = Math.Clamp((_fadeAlpha - 0.25f) / 0.63f, 0f, 1f);
        if (moteOpacity > 0.01f)
        {
            foreach (var (pos, speed, size, phase) in _motes)
            {
                float y = ((pos.Y - (float)(_elapsedSec * speed)) % vh + vh) % vh;
                float x = pos.X + (float)Math.Sin(_elapsedSec * 0.8 + phase) * 14f;
                float pulse = 0.35f + 0.45f * (float)(0.5 + 0.5 * Math.Sin(_elapsedSec * 1.9 + phase));
                int sz = Math.Max(3, (int)size);
                b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)y, sz, sz), new Color(255, 226, 152) * (pulse * moteOpacity));
            }
        }

        if (_fadeAlpha >= 0.80f)
        {
            int cardW = Math.Clamp(vw - 120, 460, 760);
            int cardH = 260;
            int cardX = (vw - cardW) / 2;
            int cardY = (vh - cardH) / 2;

            // Native parchment frame with child's happy portrait
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                cardX, cardY, cardW, cardH, new Color(252, 240, 214), 1f, drawShadow: true);

            // Portrait frame on left (happy expression frame 1 at x=64 if available)
            Rectangle portFrame = new(cardX + 24, cardY + 34, 148, 148);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                portFrame.X, portFrame.Y, portFrame.Width, portFrame.Height, Color.White, 1f, drawShadow: false);

            if (_portraitTex != null && !_portraitTex.IsDisposed)
            {
                Rectangle src = _portraitTex.Width >= 128 ? new Rectangle(64, 0, 64, 64) : new Rectangle(0, 0, 64, 64);
                Rectangle dst = new(portFrame.X + 10, portFrame.Y + 10, 128, 128);
                b.Draw(_portraitTex, dst, src, Color.White);
            }

            // Child name centered under portrait
            Vector2 nameSz = Game1.smallFont.MeasureString(_headerText);
            float nameScale = nameSz.X > 144f ? Math.Clamp(144f / nameSz.X, 0.80f, 1.0f) : 1.0f;
            Vector2 namePos = new(portFrame.X + (portFrame.Width - nameSz.X * nameScale) / 2f, portFrame.Bottom + 10f);
            GrownChildUiText.Draw(b, _headerText, Game1.smallFont, namePos, new Color(84, 42, 18), nameScale);

            // Typewriter emotional beat (fits cleanly above progress dots on all languages/resolutions)
            string full = _beats[Math.Clamp(_beatIndex, 0, _beats.Length - 1)];
            int len = _beatFullyRevealed ? full.Length : Math.Clamp((int)(_beatElapsedSec * CharsPerSecond), 0, full.Length);
            string shown = len > 0 ? full.Substring(0, len) : string.Empty;

            int textX = portFrame.Right + 22;
            int maxTextW = Math.Max(220, cardX + cardW - textX - 28);
            int dotY = cardY + cardH - 32;
            int availTextH = Math.Max(60, dotY - (cardY + 36) - 10);

            SpriteFont font = vw >= 820 ? Game1.dialogueFont : Game1.smallFont;
            string fullWrapped = Game1.parseText(full, font, maxTextW);
            Vector2 fullSz = font.MeasureString(fullWrapped);
            if (font == Game1.dialogueFont && fullSz.Y > availTextH)
            {
                font = Game1.smallFont;
                fullWrapped = Game1.parseText(full, font, maxTextW);
                fullSz = font.MeasureString(fullWrapped);
            }
            float minTextScale = vh >= 600 ? 0.90f : 0.82f;
            float textScale = fullSz.Y > availTextH ? Math.Clamp(availTextH / fullSz.Y, minTextScale, 1.0f) : 1.0f;
            int wrapW = textScale < 0.999f ? (int)(maxTextW / textScale) : maxTextW;
            string wrapped = Game1.parseText(shown, font, wrapW);
            GrownChildUiText.Draw(b, wrapped, font, new Vector2(textX, cardY + 36), Game1.textColor, textScale);

            // Progress dots (3 beats)
            int dotsStartX = textX + (maxTextW - 44) / 2;
            for (int d = 0; d < _beats.Length; d++)
            {
                Color dotColor = d == _beatIndex
                    ? new Color(182, 108, 34)
                    : (d < _beatIndex ? new Color(160, 126, 86) : new Color(196, 178, 148));
                b.Draw(Game1.staminaRect, new Rectangle(dotsStartX + d * 18, dotY, 8, 8), dotColor);
            }

            if (_beatFullyRevealed)
            {
                string hint = I18n.Get("grown_child.cutscene.continue_hint");
                Vector2 hSz = Game1.smallFont.MeasureString(hint);
                float hintPulse = 0.55f + 0.40f * (float)(0.5 + 0.5 * Math.Sin(_elapsedSec * 3.0));
                Vector2 hPos = new((vw - hSz.X) / 2f, Math.Min(vh - 38f, cardY + cardH + 22f));
                b.DrawString(Game1.smallFont, hint, hPos + new Vector2(1f, 1f), Color.Black * (0.7f * hintPulse));
                b.DrawString(Game1.smallFont, hint, hPos, new Color(246, 232, 198) * hintPulse);
            }
        }

        drawMouse(b);
    }
}
