using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// She needs help to fill herself with air: hold while she breathes in, let go while she breathes out. Nothing can go wrong, and
/// whoever does it has taken four long breaths without noticing.
/// </summary>
internal sealed class PuffRoom : PaintedRoom
{
    private const int All = 1, Out = 2, Breaths = 4;
    private const double InMs = 4200, OutMs = 5600, WaitMs = 700;

    private enum Beat { Begins, In, Full, Goes, Ends }

    private readonly HatLook _look = new();
    private readonly NPC? _voice;
    private Beat _beat = Beat.Begins;
    private double _since, _hintAt = 9000;
    private float _air;
    private int _done;
    private bool _isHeld, _wasMouse;
    private readonly bool _hadHud;
    private CloudNote? _note;

    /// <summary>The four breaths have been taken.</summary>
    internal bool IsDone { get; private set; }

    internal PuffRoom(string hat, string? pin, bool hasScarf, NPC? voice = null)
    {
        _voice = voice;
        (_look.Hat, _look.Pin, _look.HasScarf) = (hat, pin, hasScarf);
        _look.Wear("happy", "smile");
        Arrange();
        Game1.playSound("shwip");
        Say("puff.how", 1200);
        _hadHud = Game1.displayHUD;
        Game1.displayHUD = false;                   // nothing else to look at
    }

    protected override void Finish() => Game1.displayHUD |= _hadHud;

    protected override double DarkMs => 420;

    private void Say(string key, double more = 0)
    {
        string words = I18n.Get("hatcloud." + key);
        _note = new CloudNote(_voice, words, CloudMood.Breeze, 170 * Px, CloudNote.TimeFor(words) + more, Px);
    }

    // ------------------------------------------------------------------ holding and letting go
    protected override void Tell(List<int> things)
    {
        things.Add(Out);
        things.Add(All);
    }

    protected override Rectangle BoxOf(int id) => id == Out ? Box(292, 6, 20, 18) : new Rectangle(0, 0, width, height);

    protected override int Natural => All;

    protected override void Do(int id)
    {
        if (id == Out)
            GoBack();
    }

    protected override void GoBack()
    {
        Game1.playSound("bigDeSelect");
        Leave();
    }

    /// <summary>With the mouse, a finger, a key or a button of the gamepad: whatever is easier.</summary>
    private bool IsHolding()
    {
        if (Over == Out)
            return false;
        KeyboardState keys = Game1.input.GetKeyboardState();
        GamePadState pad = Game1.input.GetGamePadState();
        return Game1.input.GetMouseState().LeftButton == ButtonState.Pressed || keys.IsKeyDown(Keys.Space) || keys.IsKeyDown(Keys.Enter) || pad.IsButtonDown(Buttons.A) || pad.IsButtonDown(Buttons.X) || IsForced;
    }

    /// <summary>For the tests.</summary>
    internal bool IsForced { get; set; }

    private double Past => Age - _since;

    private void GoTo(Beat beat) => (_beat, _since) = (beat, Age);

    public override void update(GameTime time)
    {
        base.update(time);
        if (_note?.IsGone(Now) == true)
            _note = null;
        if (IsLeaving)
            return;
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        bool before = _isHeld;
        _isHeld = IsHolding();
        // the click that opened this does not count
        if (!_wasMouse)
        {
            _wasMouse = !_isHeld;
            _isHeld = false;
        }
        switch (_beat)
        {
            case Beat.Begins:
                if (_isHeld && Age > 500)
                    Breathe();
                else if (Age > _hintAt)
                {
                    _hintAt = Age + 12000;
                    Say("puff.hint");
                }
                break;
            case Beat.In:
                // whoever lets go too early only makes her stop for a moment
                if (_isHeld)
                    _air = Math.Min(1f, _air + past / (float)InMs);
                else
                    _air = Math.Max(0f, _air - past / 16000f);
                if (_air >= 1f)
                {
                    _look.Wear("big", "flat");
                    GoTo(Beat.Full);
                }
                break;
            case Beat.Full:
                if (Past > WaitMs)
                {
                    _look.Wear("closed", "o");
                    Hums("wind", 0.25f);
                    GoTo(Beat.Goes);
                }
                break;
            case Beat.Goes:
                _air = Math.Max(0f, 1f - (float)(Past / OutMs));
                if (_air > 0f)
                    break;
                _done++;
                Game1.playSound("dwop");
                Burst(Spot(160f, 92f), CloudBit.Sparkle, 6 + _done * 2, 26f, new Color(255, 246, 200), 1300);
                if (_done < Breaths)
                {
                    _look.Wear("happy", "smile");
                    GoTo(Beat.Begins);
                    _hintAt = Age + 5000;
                    if (_done == 1)
                        Say("puff.hint");
                    break;
                }
                IsDone = true;
                _look.Wear("happy", "laugh", "raised");
                Game1.playSound(SkyTune.StarCue);
                GoTo(Beat.Ends);
                break;
            case Beat.Ends when Past > 1300:
                Leave();
                break;
        }
        if (_isHeld && !before && _beat == Beat.In)
            Hums("dwoop", 0.3f);
    }

    private void Breathe()
    {
        _note?.Leave(Now);
        _look.Wear("tight", "o");
        GoTo(Beat.In);
        Hums("dwoop", 0.4f);
    }

    private static void Hums(string cue, float loud) => LiveSound.Once(cue, loud, 900);

    // ------------------------------------------------------------------ drawing
    public override void draw(SpriteBatch b)
    {
        float shown = Ease((float)Math.Clamp(Age / 500, 0, 1)) * (1f - Leaving);
        // the valley is still there behind, only softer
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, width, height), new Color(26, 30, 74) * (0.58f * shown));
        float size = 1.7f + 1.5f * Ease(_air);
        Vector2 middle = Spot(160f, 100f), feet = middle + new Vector2(0f, (16f * size + MathF.Sin((float)Age / 900f) * 2.5f) * Px);
        DrawRing(b, middle, shown);
        DrawAir(b, middle, size, shown);
        float trembles = _beat == Beat.Full ? MathF.Sin((float)Age / 24f) * 0.6f * Px : 0f;
        HatArt.Draw(b, _look, feet + new Vector2(trembles, 0f), Px * size, Age, 1f, shown, press: new Vector2(1f + _air * 0.12f, 1f));
        DrawStars(b, shown);

        string? word = _beat switch { Beat.In => "puff.in", Beat.Full or Beat.Goes => "puff.out", _ => null };
        if (word != null && _note == null)
            DrawLarge(b, I18n.Get("hatcloud." + word), Spot(160f, 20f), 5f, 280, 22, Color.White * shown, new Color(38, 44, 96) * shown);
        _note?.Draw(b, Spot(160f, 26f), middle - new Vector2(0f, 26f * size * Px * 0.8f), Now, shown);

        // the way out
        Rectangle box = BoxOf(Out);
        b.Draw(Game1.mouseCursors, new Vector2(box.Center.X, box.Center.Y), new Rectangle(337, 494, 12, 12), Color.White * (shown * (0.7f + 0.3f * SwellOf(Out))), 0f, new Vector2(6f), Px * (1f + 0.12f * SwellOf(Out)), SpriteEffects.None, 1f);
        DrawSparks(b);
        if (!IsLeaving)
            drawMouse(b, false, Over == Out ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>A ring of dots around her that fills while she breathes in and empties while she breathes out.</summary>
    private void DrawRing(SpriteBatch b, Vector2 middle, float shown)
    {
        const int dots = 44;
        float far = 82f * Px;
        for (int i = 0; i < dots; i++)
        {
            float way = i / (float)dots, angle = way * MathF.Tau - MathF.PI / 2f;
            bool isLit = way < _air;
            Vector2 at = Whole(middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle) * 0.86f) * far);
            int side = isLit ? 3 * Px : 2 * Px;
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - side / 2, (int)at.Y - side / 2, side, side), (isLit ? new Color(255, 244, 190) : new Color(150, 176, 226) * 0.55f) * shown);
        }
    }

    /// <summary>The air that goes in, and the air that comes out.</summary>
    private void DrawAir(SpriteBatch b, Vector2 middle, float size, float shown)
    {
        bool isIn = _beat == Beat.In && _isHeld;
        if (!isIn && _beat != Beat.Goes)
            return;
        for (int i = 0; i < 22; i++)
        {
            float t = (float)((Age / (isIn ? 1500 : 2300) + i * 0.137) % 1), angle = i * 2.399f, far = MathHelper.Lerp(150f, 20f * size, isIn ? Ease(t) : 1f - Ease(t)) * Px;
            Vector2 at = middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle) * 0.62f) * far;
            CloudBits.Draw(b, i % 3 == 0 ? CloudBit.Leaf : CloudBit.Puff, at, Color.White * (shown * 0.7f * MathF.Sin(t * MathF.PI)), Px * (i % 3 == 0 ? 0.8f : 0.6f), t * 4f + i);
        }
    }

    /// <summary>One star for each breath.</summary>
    private void DrawStars(SpriteBatch b, float shown)
    {
        for (int i = 0; i < Breaths; i++)
        {
            bool isLit = i < _done;
            CloudBits.Draw(b, CloudBit.Star, Spot(160f + (i - (Breaths - 1) / 2f) * 20f, 170f), (isLit ? Color.White : new Color(120, 140, 200) * 0.5f) * shown, Px * (isLit ? 1.2f : 1f));
        }
    }
}
