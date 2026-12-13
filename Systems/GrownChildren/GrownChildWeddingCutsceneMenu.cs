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
/// Emotional 3-beat Wedding Cutscene Menu for a Grown Child and their Valley/Mod partner (v8.4.0):
/// - Soft twilight velvety backdrop with floating golden/rose wedding petals.
/// - Side-by-side real 64x64 portraits scaled 2x (128x128) of Child and Partner with a pulsing heart between them.
/// - 3 poetic typewriter beats in crisp Game1.smallFont 1.0f (with both married-parents and solo-parent variants).
/// - 0 RenderTarget2D, 0 Game1.ticks (pure GameTime), strict Dispose lifecycle, PC/Gamepad/Android touch ready.
/// </summary>
public sealed class GrownChildWeddingCutsceneMenu : IClickableMenu
{
    private static readonly Rectangle HeartIconSrc = new(211, 428, 7, 6);

    private readonly Farmer _owner;
    private readonly string _coupleHeader;
    private readonly string[] _beats;
    private readonly Action? _onCompleted;

    private Texture2D? _childPortraitTex;
    private bool _ownsChildPortraitTex;
    private Texture2D? _partnerPortraitTex;

    private readonly List<(Vector2 Pos, float SpeedY, float DriftX, float Size, float Phase, Color Tint)> _petals = new();

    private double _elapsedSec;
    private double _beatElapsedSec;
    private int _beatIndex;
    private float _fadeAlpha;
    private bool _beatFullyRevealed;
    private bool _completedInvoked;

    private const double FadeDurationSec = 0.85;
    private const double CharsPerSecond = 34.0;

    public GrownChildWeddingCutsceneMenu(
        Farmer owner,
        GrownChildProfile profile,
        NPC? childNpc,
        NPC? partnerNpc,
        Action? onCompleted)
        : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height, showUpperRightCloseButton: false)
    {
        _owner = owner ?? Game1.player;
        _onCompleted = onCompleted;
        profile ??= new GrownChildProfile();

        string childName = string.IsNullOrWhiteSpace(profile.DisplayName) ? I18n.Get("grown_child.creator.default_name") : profile.DisplayName;
        string partnerName = partnerNpc?.displayName ?? (string.IsNullOrWhiteSpace(profile.PartnerNpcId) ? "Partner" : profile.PartnerNpcId);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, _owner);
        string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, _owner, out _);
        bool hasSpouseParent = !string.IsNullOrWhiteSpace(spouseParentTitle);

        _coupleHeader = $"{childName}  &  {partnerName}";

        var tokens = new
        {
            childName,
            partnerName,
            parentTitle,
            spouseParentTitle = hasSpouseParent ? spouseParentTitle : parentTitle
        };

        _beats = new[]
        {
            I18n.Get("grown_child.wedding.beat1", tokens),
            I18n.Get(hasSpouseParent ? "grown_child.wedding.beat2_spouse" : "grown_child.wedding.beat2_solo", tokens),
            I18n.Get("grown_child.wedding.beat3", tokens)
        };

        // Resolve portraits safely without owning Game1's cached NPC portraits
        if (childNpc?.Portrait != null && !childNpc.Portrait.IsDisposed)
        {
            _childPortraitTex = childNpc.Portrait;
            _ownsChildPortraitTex = false;
        }
        else
        {
            _childPortraitTex = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(profile);
            _ownsChildPortraitTex = _childPortraitTex != null;
        }

        if (partnerNpc?.Portrait != null && !partnerNpc.Portrait.IsDisposed)
        {
            _partnerPortraitTex = partnerNpc.Portrait;
        }

        int vw = Math.Max(640, Game1.uiViewport.Width);
        int vh = Math.Max(480, Game1.uiViewport.Height);
        var rng = new Random(8401);
        Color[] palette =
        {
            new(255, 224, 150),
            new(255, 200, 214),
            new(255, 245, 220),
            new(242, 212, 168)
        };
        for (int i = 0; i < 28; i++)
        {
            _petals.Add((
                new Vector2(rng.Next(20, vw - 20), rng.Next(20, vh - 20)),
                14f + (float)rng.NextDouble() * 18f,
                10f + (float)rng.NextDouble() * 16f,
                4f + (float)rng.NextDouble() * 4f,
                (float)(rng.NextDouble() * Math.PI * 2.0),
                palette[i % palette.Length]));
        }

        try { Game1.playSound("yoba"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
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

        if (_fadeAlpha < 0.92f)
        {
            _fadeAlpha = Math.Min(0.92f, (float)(_elapsedSec / FadeDurationSec) * 0.92f);
            return;
        }

        _beatElapsedSec += dt;
        string full = _beats[Math.Clamp(_beatIndex, 0, _beats.Length - 1)];
        if ((int)(_beatElapsedSec * CharsPerSecond) >= full.Length)
        {
            _beatFullyRevealed = true;
        }
    }

    private void AdvanceOrComplete()
    {
        if (_fadeAlpha < 0.80f)
        {
            _fadeAlpha = 0.92f;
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
            try
            {
                if (_beatIndex == 1)
                    Game1.playSound("dwop");
                else
                    Game1.playSound("getNewSpecialItem");
            }
            catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
            return;
        }

        CompleteAndClose();
    }

    private void CompleteAndClose()
    {
        if (_completedInvoked)
            return;

        _completedInvoked = true;
        try { Game1.playSound("getNewSpecialItem"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
        exitThisMenuNoSound();
        try { _onCompleted?.Invoke(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        AdvanceOrComplete();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape)
        {
            CompleteAndClose();
            return;
        }
        if (key is Keys.Enter or Keys.Space or Keys.E)
        {
            AdvanceOrComplete();
        }
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b is Buttons.A or Buttons.X)
            AdvanceOrComplete();
        else if (b == Buttons.B)
            CompleteAndClose();
    }

    private void DisposeOwnedResources()
    {
        if (_ownsChildPortraitTex && _childPortraitTex != null)
        {
            try { _childPortraitTex.Dispose(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
        }
        _childPortraitTex = null;
        _ownsChildPortraitTex = false;
        _partnerPortraitTex = null;
    }

    protected override void cleanupBeforeExit()
    {
        DisposeOwnedResources();
        if (!_completedInvoked)
        {
            _completedInvoked = true;
            if (Context.IsWorldReady)
            {
                try { _onCompleted?.Invoke(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
            }
        }
        base.cleanupBeforeExit();
        NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void emergencyShutDown()
    {
        DisposeOwnedResources();
        if (!_completedInvoked)
        {
            _completedInvoked = true;
            if (Context.IsWorldReady)
            {
                try { _onCompleted?.Invoke(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Wedding", swallowedEx); }
            }
        }
        base.emergencyShutDown();
        NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void draw(SpriteBatch b)
    {
        int vw = Game1.uiViewport.Width;
        int vh = Game1.uiViewport.Height;

        // Soft twilight backdrop
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, vw, vh), new Color(14, 11, 24) * _fadeAlpha);

        // Floating golden & rose wedding petals
        float petalOpacity = Math.Clamp((_fadeAlpha - 0.25f) / 0.67f, 0f, 1f);
        if (petalOpacity > 0.01f)
        {
            foreach (var (pos, speedY, driftX, size, phase, tint) in _petals)
            {
                float y = (pos.Y + (float)(_elapsedSec * speedY)) % vh;
                float x = pos.X + (float)Math.Sin(_elapsedSec * 1.1 + phase) * driftX;
                float pulse = 0.45f + 0.45f * (float)(0.5 + 0.5 * Math.Sin(_elapsedSec * 2.1 + phase));
                int sz = Math.Max(4, (int)size);
                b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)y, sz, sz), tint * (pulse * petalOpacity));
            }
        }

        if (_fadeAlpha >= 0.85f)
        {
            // Side-by-side 128x128 portraits with pulsing heart between them
            int pSize = 128;
            int gap = 92;
            int totalW = pSize * 2 + gap;
            int topY = Math.Max(46, vh / 2 - 190);
            int leftX = (vw - totalW) / 2;
            int rightX = leftX + pSize + gap;

            Rectangle leftFrame = new(leftX - 8, topY - 8, pSize + 16, pSize + 16);
            Rectangle rightFrame = new(rightX - 8, topY - 8, pSize + 16, pSize + 16);

            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                leftFrame.X, leftFrame.Y, leftFrame.Width, leftFrame.Height, new Color(255, 244, 224), 1f, drawShadow: false);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
                rightFrame.X, rightFrame.Y, rightFrame.Width, rightFrame.Height, new Color(255, 244, 224), 1f, drawShadow: false);

            // Happy expression (frame 1 = 64,0) if sheet is >= 128px wide, otherwise neutral (0,0)
            if (_childPortraitTex != null && !_childPortraitTex.IsDisposed)
            {
                Rectangle srcC = _childPortraitTex.Width >= 128 ? new Rectangle(64, 0, 64, 64) : new Rectangle(0, 0, 64, 64);
                b.Draw(_childPortraitTex, new Rectangle(leftX, topY, pSize, pSize), srcC, Color.White);
            }
            if (_partnerPortraitTex != null && !_partnerPortraitTex.IsDisposed)
            {
                Rectangle srcP = _partnerPortraitTex.Width >= 128 ? new Rectangle(64, 0, 64, 64) : new Rectangle(0, 0, 64, 64);
                b.Draw(_partnerPortraitTex, new Rectangle(rightX, topY, pSize, pSize), srcP, Color.White);
            }

            // Pulsing heart icon centered between portraits
            float heartScale = 5.0f + 0.55f * (float)Math.Sin(_elapsedSec * 3.6);
            float hw = HeartIconSrc.Width * heartScale;
            float hh = HeartIconSrc.Height * heartScale;
            Vector2 heartPos = new(vw / 2f - hw / 2f, topY + pSize / 2f - hh / 2f);
            b.Draw(Game1.mouseCursors, heartPos, HeartIconSrc, Color.White, 0f, Vector2.Zero, heartScale, SpriteEffects.None, 0.95f);

            // Couple header label fitted safely to viewport width
            Vector2 hdrRawSz = Game1.smallFont.MeasureString(_coupleHeader);
            float hdrMaxW = Math.Max(220f, vw - 80f);
            float hdrScale = hdrRawSz.X > hdrMaxW ? Math.Clamp(hdrMaxW / hdrRawSz.X, 0.78f, 1.0f) : 1.0f;
            Vector2 hdrSz = hdrRawSz * hdrScale;
            Vector2 hdrPos = new((vw - hdrSz.X) / 2f, topY + pSize + 22f);
            b.DrawString(Game1.smallFont, _coupleHeader, hdrPos + new Vector2(2f, 2f), Color.Black * 0.85f, 0f, Vector2.Zero, hdrScale, SpriteEffects.None, 0.9f);
            b.DrawString(Game1.smallFont, _coupleHeader, hdrPos, new Color(255, 228, 152), 0f, Vector2.Zero, hdrScale, SpriteEffects.None, 0.91f);

            // Poetic typewriter narration beat fitted cleanly above progress dots on all 11 languages
            string full = _beats[Math.Clamp(_beatIndex, 0, _beats.Length - 1)];
            int len = _beatFullyRevealed ? full.Length : Math.Clamp((int)(_beatElapsedSec * CharsPerSecond), 0, full.Length);
            string shown = len > 0 ? full.Substring(0, len) : string.Empty;

            int maxTextW = Math.Clamp(vw - 120, 320, 820);
            float textTopY = hdrPos.Y + hdrSz.Y + 22f;
            int maxTextH = Math.Max(64, (vh - 116) - (int)textTopY);
            string fullWrapped = Game1.parseText(full, Game1.smallFont, maxTextW);
            Vector2 fullSz = Game1.smallFont.MeasureString(fullWrapped);
            float textScale = fullSz.Y > maxTextH ? Math.Clamp(maxTextH / fullSz.Y, 0.78f, 1.0f) : 1.0f;
            int wrapW = textScale < 0.999f ? (int)(maxTextW / textScale) : maxTextW;
            string wrapped = Game1.parseText(shown, Game1.smallFont, wrapW);
            Vector2 tSz = Game1.smallFont.MeasureString(wrapped) * textScale;
            Vector2 tPos = new((vw - tSz.X) / 2f, textTopY);

            b.DrawString(Game1.smallFont, wrapped, tPos + new Vector2(2f, 2f), Color.Black * 0.85f, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0.9f);
            b.DrawString(Game1.smallFont, wrapped, tPos, new Color(255, 246, 228), 0f, Vector2.Zero, textScale, SpriteEffects.None, 0.91f);

            // 3 progress dots
            int dotY = Math.Min(vh - 102, (int)(tPos.Y + tSz.Y + 28f));
            int dotsStartX = vw / 2 - 22;
            for (int d = 0; d < _beats.Length; d++)
            {
                Color dotColor = d == _beatIndex
                    ? new Color(255, 212, 168)
                    : (d < _beatIndex ? new Color(200, 180, 160) * 0.75f : new Color(125, 118, 138) * 0.45f);
                b.Draw(Game1.staminaRect, new Rectangle(dotsStartX + d * 18, dotY, 8, 8), dotColor);
            }

            if (_beatFullyRevealed)
            {
                string hint = I18n.Get("grown_child.cutscene.continue_hint");
                Vector2 hSz = Game1.smallFont.MeasureString(hint);
                float hintPulse = 0.55f + 0.40f * (float)(0.5 + 0.5 * Math.Sin(_elapsedSec * 3.0));
                Vector2 hPos = new((vw - hSz.X) / 2f, vh - 58f);
                b.DrawString(Game1.smallFont, hint, hPos + new Vector2(1f, 1f), Color.Black * (0.7f * hintPulse));
                b.DrawString(Game1.smallFont, hint, hPos, new Color(242, 224, 192) * hintPulse);
            }
        }

        drawMouse(b);
    }
}
