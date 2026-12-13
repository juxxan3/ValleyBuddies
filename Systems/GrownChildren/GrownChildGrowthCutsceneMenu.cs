using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Menus;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Atmospheric 4-act black-screen growth cutscene (v8.3.0):
/// - Act 1: Smooth velvety fade to night/dawn dark backdrop with floating golden dust motes.
/// - Act 2: 3 poetic typewriter beats rendered cleanly at 1.0f scale (PC mouse/keyboard, Gamepad, Android touch).
/// - Act 3: Seamless handoff into GrownChildCreatorMenu over the exact same starry dark backdrop.
/// - Act 4: Upon confirm, promotes the toddler, places the newly grown child beside the parent in FarmHouse/Cabin,
///   plays "getNewSpecialItem", emotes, and opens their first "$h" portrait dialogue.
/// 0 RenderTarget2D, 0 Game1.ticks (pure GameTime animation), 0 Harmony patches.
/// </summary>
public sealed class GrownChildGrowthCutsceneMenu : IClickableMenu
{
    private readonly Farmer _owner;
    private readonly Child? _vanillaChild;
    private readonly int _slotIndex;
    private readonly string _childDisplayName;
    private readonly string[] _beats;

    private readonly List<(Vector2 Pos, float Speed, float Size, float Phase)> _motes = new();

    private double _elapsedSec;
    private double _beatElapsedSec;
    private int _beatIndex;
    private float _fadeAlpha;
    private bool _beatFullyRevealed;
    private bool _closedOrHandedOff;

    private const double FadeDurationSec = 0.85;
    private const double CharsPerSecond = 34.0;

    public GrownChildGrowthCutsceneMenu(Farmer owner, Child? vanillaChild, int slotIndex)
        : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height, showUpperRightCloseButton: false)
    {
        _owner = owner ?? Game1.player;
        _vanillaChild = vanillaChild;
        _slotIndex = slotIndex;

        _childDisplayName = vanillaChild != null
            ? (string.IsNullOrWhiteSpace(vanillaChild.displayName) ? vanillaChild.Name : vanillaChild.displayName)
            : I18n.Get("grown_child.creator.default_name");

        var tokens = new { childName = _childDisplayName };
        _beats = new[]
        {
            I18n.Get("grown_child.cutscene.beat1", tokens),
            I18n.Get("grown_child.cutscene.beat2", tokens),
            I18n.Get("grown_child.cutscene.beat3", tokens)
        };

        int vw = Math.Max(640, Game1.uiViewport.Width);
        int vh = Math.Max(480, Game1.uiViewport.Height);
        var rng = new Random(8301);
        for (int i = 0; i < 22; i++)
        {
            _motes.Add((
                new Vector2(rng.Next(24, vw - 24), rng.Next(24, vh - 24)),
                10f + (float)rng.NextDouble() * 14f,
                3f + (float)rng.NextDouble() * 4f,
                (float)(rng.NextDouble() * Math.PI * 2.0)));
        }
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

        if (_fadeAlpha < 0.94f)
        {
            _fadeAlpha = Math.Min(0.94f, (float)(_elapsedSec / FadeDurationSec) * 0.94f);
            return;
        }

        _beatElapsedSec += dt;
        string full = _beats[Math.Clamp(_beatIndex, 0, _beats.Length - 1)];
        int visibleChars = (int)(_beatElapsedSec * CharsPerSecond);
        if (visibleChars >= full.Length)
        {
            _beatFullyRevealed = true;
        }
    }

    private void AdvanceOrReveal()
    {
        if (_closedOrHandedOff)
            return;

        if (_fadeAlpha < 0.80f)
        {
            _fadeAlpha = 0.94f;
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
                else if (_beatIndex == 2)
                    Game1.playSound("yoba");
            }
            catch (Exception soundEx)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Cutscene] Beat sound skipped: {soundEx.Message}", LogLevel.Trace);
            }
            return;
        }

        // Act 3: Seamless handoff into GrownChildCreatorMenu over the exact same dark starry backdrop
        OpenCreatorSeamlessly();
    }

    private void OpenCreatorSeamlessly()
    {
        if (_closedOrHandedOff)
            return;
        _closedOrHandedOff = true;
        Game1.playSound("smallSelect");

        try
        {
            if (_vanillaChild != null)
            {
                var creator = GrownChildCreatorMenu.CreateForPromotion(
                    _owner,
                    _vanillaChild,
                    _slotIndex,
                    confirmedProfile => CompletePromotionReveal(_owner, _vanillaChild, _slotIndex, confirmedProfile),
                    darkCinematicBackdrop: true);
                Game1.activeClickableMenu = creator;
            }
            else
            {
                // QA Preview fallback when no vanilla toddler exists in the save
                var previewCreator = GrownChildCreatorMenu.CreateForQaPreview(_owner, null, darkCinematicBackdrop: true);
                Game1.activeClickableMenu = previewCreator;
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Cutscene] Failed to open GrownChildCreatorMenu: {ex}", LogLevel.Error);
            exitThisMenuNoSound();
        }
    }

    /// <summary>
    /// Act 4: Executes real promotion (Host or Co-op Farmhand), places the grown child near the parent in FarmHouse/Cabin,
    /// plays "getNewSpecialItem", emotes, and opens their first "$h" portrait dialogue.
    /// </summary>
    public static void CompletePromotionReveal(Farmer owner, Child child, int slotIndex, GrownChildProfile confirmedProfile)
    {
        if (Context.IsMainPlayer)
        {
            if (GrownChildRegistryService.Instance.PromoteVanillaChild(owner, child, slotIndex, confirmedProfile, out _))
            {
                Game1.playSound("getNewSpecialItem");
                var grownNpc = Game1.getCharacterFromName(confirmedProfile.ChildNpcId, mustBeVillager: false);
                if (grownNpc != null)
                {
                    // Place newly grown child comfortably beside the parent inside FarmHouse / Cabin for the reveal.
                    // v9.0.1 Only when the parent is really standing in their own home: growth can now start from the
                    // Family Hub or the Ginger Island farmhouse, and the parent's tile there means nothing in the FarmHouse map
                    // (the grown NPC then simply stays where SpawnOrRefreshGrownNpc placed it at home).
                    var home = Utility.getHomeOfFarmer(owner);
                    var targetLoc = home != null && owner.currentLocation != null
                        && string.Equals(owner.currentLocation.NameOrUniqueName, home.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                        ? home
                        : null;
                    if (targetLoc != null)
                    {
                        Point nearParent = NpcActionExecutor.GetAdjacentWalkableTile(targetLoc, owner.TilePoint, owner.TilePoint, grownNpc);
                        if (nearParent != Point.Zero)
                        {
                            grownNpc.controller = null;
                            grownNpc.temporaryController = null;
                            grownNpc.Halt();
                            Game1.warpCharacter(grownNpc, targetLoc.NameOrUniqueName, nearParent.ToVector2());
                        }
                    }

                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(confirmedProfile, owner);
                    string revealLine = I18n.Get("grown_child.cutscene.reveal_greeting", new
                    {
                        parentTitle,
                        childName = confirmedProfile.DisplayName
                    });

                    grownNpc.faceGeneralDirection(owner.Position);
                    grownNpc.doEmote(20);

                    DelayedAction.functionAfterDelay(() =>
                    {
                        if (!Context.IsWorldReady || Game1.eventUp)
                            return;
                        try
                        {
                            var prevAfter = Game1.afterDialogues;
                            Game1.afterDialogues = () =>
                            {
                                try { prevAfter?.Invoke(); }
                                catch (Exception afterEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Cutscene] Previous afterDialogues callback failed: {afterEx.Message}", LogLevel.Debug); }
                                GrownChildHouseholdRoutineService.Instance.TriggerImmediateLivingMotionAfterPromotion(confirmedProfile);
                            };
                            Game1.DrawDialogue(new Dialogue(grownNpc, null, $"{revealLine}$h"));
                        }
                        catch (Exception revealEx)
                        {
                            ModEntry.ModMonitor?.Log($"[GrownChildren][Cutscene] Reveal dialogue fell back to a speech bubble: {revealEx.Message}", LogLevel.Debug);
                            ModEntry.ConversationBridge.ShowCompanionBubble(grownNpc, revealLine, 5000);
                            GrownChildHouseholdRoutineService.Instance.TriggerImmediateLivingMotionAfterPromotion(confirmedProfile);
                        }
                    }, 120);
                }
            }
        }
        else
        {
            Game1.playSound("getNewSpecialItem");
            ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(
                confirmedProfile,
                isNewPromotion: true,
                slotIndex: slotIndex,
                sourceChildName: child.Name);
        }
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        AdvanceOrReveal();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_closedOrHandedOff)
            return;
        if (key == Keys.Escape)
        {
            _closedOrHandedOff = true;
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
            return;
        }
        if (key is Keys.Enter or Keys.Space or Keys.E)
        {
            AdvanceOrReveal();
        }
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (_closedOrHandedOff)
            return;
        if (b is Buttons.A or Buttons.X)
        {
            AdvanceOrReveal();
        }
        else if (b == Buttons.B)
        {
            _closedOrHandedOff = true;
            Game1.playSound("bigDeSelect");
            exitThisMenuNoSound();
        }
    }

    public override void draw(SpriteBatch b)
    {
        int vw = Game1.uiViewport.Width;
        int vh = Game1.uiViewport.Height;

        // Act 1: Velvety dark backdrop
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, vw, vh), new Color(8, 7, 14) * _fadeAlpha);

        // Soft floating golden dawn motes
        float moteOpacity = Math.Clamp((_fadeAlpha - 0.25f) / 0.69f, 0f, 1f);
        if (moteOpacity > 0.01f)
        {
            foreach (var (pos, speed, size, phase) in _motes)
            {
                float y = ((pos.Y - (float)(_elapsedSec * speed)) % vh + vh) % vh;
                float x = pos.X + (float)Math.Sin(_elapsedSec * 0.8 + phase) * 14f;
                float pulse = 0.35f + 0.45f * (float)(0.5 + 0.5 * Math.Sin(_elapsedSec * 1.9 + phase));
                int sz = Math.Max(3, (int)size);
                b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)y, sz, sz), new Color(255, 226, 150) * (pulse * moteOpacity));
            }
        }

        // Act 2: Poetic narration beat with crisp 1.0f typewriter typography
        if (_fadeAlpha >= 0.88f)
        {
            string full = _beats[Math.Clamp(_beatIndex, 0, _beats.Length - 1)];
            int len = _beatFullyRevealed ? full.Length : Math.Clamp((int)(_beatElapsedSec * CharsPerSecond), 0, full.Length);
            string shown = len > 0 ? full.Substring(0, len) : string.Empty;

            SpriteFont font = vw >= 820 ? Game1.dialogueFont : Game1.smallFont;
            int maxTextW = Math.Clamp(vw - 140, 320, 820);
            int maxTextH = Math.Max(100, vh - 190);
            string fullWrapped = Game1.parseText(full, font, maxTextW);
            Vector2 fullSz = font.MeasureString(fullWrapped);
            if (font == Game1.dialogueFont && fullSz.Y > maxTextH)
            {
                font = Game1.smallFont;
                fullWrapped = Game1.parseText(full, font, maxTextW);
                fullSz = font.MeasureString(fullWrapped);
            }
            float textScale = fullSz.Y > maxTextH ? Math.Clamp(maxTextH / fullSz.Y, 0.80f, 1.0f) : 1.0f;
            int wrapW = textScale < 0.999f ? (int)(maxTextW / textScale) : maxTextW;
            string wrapped = Game1.parseText(shown, font, wrapW);
            Vector2 sz = font.MeasureString(wrapped) * textScale;
            Vector2 pos = new((vw - sz.X) / 2f, Math.Max(36f, (vh - sz.Y) / 2f - 12f));

            // Soft dark shadow + warm cream text for crisp readability on black
            b.DrawString(font, wrapped, pos + new Vector2(2f, 2f), Color.Black * 0.85f, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0.9f);
            b.DrawString(font, wrapped, pos, new Color(255, 245, 224), 0f, Vector2.Zero, textScale, SpriteEffects.None, 0.91f);

            // Subtle progress dots (3 beats)
            int dotY = Math.Min(vh - 96, (int)(pos.Y + sz.Y + 34f));
            int dotsStartX = vw / 2 - 22;
            for (int d = 0; d < _beats.Length; d++)
            {
                Color dotColor = d == _beatIndex
                    ? new Color(255, 222, 138)
                    : (d < _beatIndex ? new Color(190, 175, 145) * 0.75f : new Color(120, 115, 130) * 0.45f);
                b.Draw(Game1.staminaRect, new Rectangle(dotsStartX + d * 18, dotY, 8, 8), dotColor);
            }

            // Bottom subtle continue hint once beat finishes revealing
            if (_beatFullyRevealed)
            {
                string hint = I18n.Get("grown_child.cutscene.continue_hint");
                Vector2 hSz = Game1.smallFont.MeasureString(hint);
                float hintPulse = 0.55f + 0.40f * (float)(0.5 + 0.5 * Math.Sin(_elapsedSec * 3.0));
                Vector2 hPos = new((vw - hSz.X) / 2f, vh - 68f);
                b.DrawString(Game1.smallFont, hint, hPos + new Vector2(1f, 1f), Color.Black * (0.7f * hintPulse));
                b.DrawString(Game1.smallFont, hint, hPos, new Color(236, 220, 185) * hintPulse);
            }
        }

        drawMouse(b);
    }

    protected override void cleanupBeforeExit()
    {
        _closedOrHandedOff = true;
        base.cleanupBeforeExit();
        NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }

    public override void emergencyShutDown()
    {
        _closedOrHandedOff = true;
        base.emergencyShutDown();
        NpcActionExecutor.EnsurePlayerControlReleased(_owner, _owner?.currentLocation, forceWhileMenuClosing: true);
    }
}
