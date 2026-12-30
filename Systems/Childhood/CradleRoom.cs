using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// The baby cries at night, and the player rocks the cradle: each push at the right moment plays one bar of a lullaby and lights
/// some of the stars of the wall, until the baby is asleep.
/// </summary>
internal sealed class CradleRoom : FamilyRoom
{
    private const int Crib = 1;
    private const double SwingMs = 2300, NoteMs = 360;
    private const float CribX = 110f, CribY = 58f, Floor = 133f, YouX = 230f, MateX = 64f, Near = 0.62f;
    private static readonly Rectangle Glass = new(20, 18, 68, 58), Back = new(0, 0, 100, 44), Front = new(0, 46, 100, 40), Ring = new(104, 0, 64, 9);
    private static readonly Color Dim = new(196, 200, 234);

    /// <summary>One bar for each push, in semitones over the first note.</summary>
    private static readonly int[][] Song =
    {
        new[] { 4, 7, 12 }, new[] { 11, 7, 4 }, new[] { 5, 9, 12 }, new[] { 9, 7 }, new[] { 4, 7, 12 }, new[] { 12, 9, 5 }, new[] { 7, 5, 2 }, new[] { 0 }
    };

    private enum Beat { Cries, Rocks, Sleeps, Mate }

    private readonly Farmer _me;
    private readonly Little _child;
    private readonly bool _isGrandchild;
    private readonly NPC? _mate;
    private readonly bool _isFirst;
    private readonly int _need;
    private readonly Action _after;
    private readonly List<(double At, int Tone)> _notes = new();
    private readonly object _names;

    private Beat _step;
    private int _good;
    private float _phase = MathF.PI, _reach, _wanted;
    private bool _isPushed;
    private double _pushedAt = -10000, _fussAt = -10000, _sleepAt = -1;

    /// <param name="after">Only when the baby has fallen asleep.</param>
    internal CradleRoom(Farmer me, Little child, NPC? mate, bool isFirst, Action after, bool isGrandchild = false)
    {
        (_me, _child, _mate, _isFirst, _after) = (me, child, mate, isFirst, after);
        _need = isFirst ? Song.Length : 4;
        _names = new { childName = child.Name, npcName = mate?.displayName ?? string.Empty };
        Arrange();
        _step = Beat.Cries;
        _isGrandchild = isGrandchild;
        Read(isGrandchild ? "cradle.grand.cries" : isFirst ? mate != null ? "cradle.cries" : "cradle.cries.alone" : "cradle.again", _names);
        Speak(null, "cradle.waa", CloudMood.Sad, new Vector2(CribX + 66f, CribY + 8f), 10f, _names);
    }

    private bool IsAsleep => _step >= Beat.Sleeps;

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_step == Beat.Rocks)
            things.Add(Crib);
    }

    protected override Rectangle BoxOf(int id) => id == Crib ? Box((int)CribX - 8, (int)CribY - 6, 124, 88) : Rectangle.Empty;

    protected override int Behind(int x, int y) => _step == Beat.Rocks ? Nothing : Page;

    protected override int Natural => _step == Beat.Rocks ? Crib : Page;

    protected override void Finish()
    {
        if (IsAsleep)
            _after();
    }

    // ------------------------------------------------------------------ as it goes on
    protected override void Do(int id)
    {
        if (id == Crib)
        {
            Push();
            return;
        }
        if (Hurry())
            return;
        switch (_step)
        {
            case Beat.Cries:
                _step = Beat.Rocks;
                Turn();
                Speak(null, "cradle.how", CloudMood.Night, new Vector2(CribX + 50f, CribY - 2f), 0f, _names);
                break;
            case Beat.Sleeps when _isFirst && _mate != null:
                _step = Beat.Mate;
                Turn();
                break;
            case Beat.Sleeps:
                LeaveOnce();
                break;
            case Beat.Mate when Since > 2000:
                LeaveOnce();
                break;
        }
    }

    private void Push()
    {
        if (_isPushed || _sleepAt >= 0)
            return;
        bool isStill = _reach < 0.2f;
        if (!isStill && MathF.Sin(_phase) < Near)
        {
            // too soon or too late: the cradle goes on, and the baby looks at you
            _fussAt = Age;
            Game1.playSound("shwip");
            return;
        }
        if (isStill)
            _phase = MathF.PI / 2f;
        (_isPushed, _wanted, _pushedAt) = (true, 1f, Age);
        int[] bar = Song[Math.Min(_good, Song.Length - 1)];
        if (_need < Song.Length && _good == _need - 1)
            bar = Song[^1];
        for (int i = 0; i < bar.Length; i++)
            _notes.Add((Age + i * NoteMs, bar[i]));
        _good++;
        if (_good == 1)
            Speak(null, "cradle.waa", CloudMood.Sad, new Vector2(CribX + 66f, CribY + 8f), 10f, _names);
        else if (_good == (_need + 1) / 2)
            Speak(null, "cradle.sniff", CloudMood.Sleepy, new Vector2(CribX + 66f, CribY + 8f), 10f, _names);
        else if (_good == _need - 1)
            Hush();
        if (_good == _need)
            _sleepAt = Age + 1900;
    }

    public override void update(GameTime time)
    {
        base.update(time);
        double past = time.ElapsedGameTime.TotalMilliseconds;
        _phase = (_phase + (float)(past / SwingMs) * MathF.Tau) % MathF.Tau;
        // nobody pushes, and it stops little by little
        _wanted = Math.Max(0f, _wanted - (float)past / 9000f);
        _reach += (_wanted - _reach) * (1f - MathF.Exp(-(float)past / 500f));
        if (MathF.Sin(_phase) < 0f)
            _isPushed = false;
        for (int i = _notes.Count - 1; i >= 0; i--)
        {
            if (Age < _notes[i].At)
                continue;
            SkyTune.Sing(_notes[i].Tone, 0.8f);
            Burst(Spot(YouX - 6f, Floor - 62f), CloudBit.Note, 1, 15f, new Color(255, 236, 170));
            _notes.RemoveAt(i);
        }
        if (IsLeaving)
            return;
        if (_step == Beat.Rocks && _sleepAt >= 0 && Age > _sleepAt)
        {
            _step = Beat.Sleeps;
            Read("cradle.sleeps", _names);
            Burst(Spot(CribX + 70f, CribY + 10f), CloudBit.HeartSmall, 6, 18f);
        }
        else if (_step == Beat.Mate && IsSilent && Since > 1400)
        {
            Speak(_mate, _isGrandchild ? "cradle.grand.mate" : "cradle.mate", CloudMood.Night, new Vector2(MateX, Floor - 60f), 30f, _names);
        }
    }

    // ------------------------------------------------------------------ how it is drawn
    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        Texture2D bits = WardrobeModule.Art("assets/evening/cradle_bits.png");
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawNight(b, age);
        b.Draw(WardrobeModule.Art("assets/evening/cradle_room.png"), Spot(-80f, -40f), null, Dim, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawStars(b, age);
        DuoInk.Soft(b, Spot(268f, 66f), 150f * Px, 120f * Px, new Color(255, 220, 140), 0.42f + 0.02f * MathF.Sin(age * 0.0016f));
        DrawMobile(b, bits, age);
        DrawCrib(b, bits, age);
        DrawPeople(b, age);
        DrawPage(b, hasMore: true);
        DrawNotes(b);
        DrawSparks(b);
        DrawDark(b);
        if (!IsDone)
            drawMouse(b, false, Over == Crib ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>What is seen through the window: stars, or the rain of tonight.</summary>
    private void DrawNight(SpriteBatch b, float age)
    {
        for (int i = 0; i < 4; i++)
            Fill(b, Glass.X, Glass.Y + i * 15f, Glass.Width, 15f, Color.Lerp(new Color(18, 20, 58), new Color(44, 50, 112), i / 3f));
        if (Game1.isRaining)
        {
            for (int i = 0; i < 16; i++)
                Fill(b, Glass.X + (Hash(i, 5) % 66 + 66f - (age * 0.01f + i * 3f) % 20f) % 66f, Glass.Y + (age / 520f + i * 0.21f) % 1f * 52f, 1f, 5f, new Color(170, 196, 236) * 0.55f);
            return;
        }
        for (int i = 0; i < 18; i++)
            Fill(b, Glass.X + 2f + Hash(i, 1) % 63, Glass.Y + 2f + Hash(i, 2) % 48, 1f, 1f, Color.White * (0.45f + 0.4f * MathF.Sin(age * 0.002f + i * 1.7f)));
        CloudBits.Draw(b, CloudBit.Moon, Whole(Spot(72f, 32f)), Color.White, Px * 1.4f);
    }

    /// <summary>The stars painted on the wall light up as the song goes on.</summary>
    private void DrawStars(SpriteBatch b, float age)
    {
        float lit = _good / (float)_need, last = Math.Clamp((float)(Age - _pushedAt) / 900f, 0f, 1f);
        for (int row = 0; row < 4; row++)
        {
            for (int i = 0; i < 24; i++)
            {
                int turn = Hash(i, row + 40) % 1000;
                if ((i + row) % 3 == 0 || turn >= lit * 1000f)
                    continue;
                float x = -69.5f + i * 20 + (row % 2 == 1 ? 10 : 0), y = 16.5f + row * 20, shine = (turn >= (_good - 1) / (float)_need * 1000f ? last : 1f) * (0.75f + 0.25f * MathF.Sin(age * 0.003f + i + row * 2f));
                DuoInk.Soft(b, Spot(x, y), 15f * Px, 15f * Px, new Color(255, 232, 150), 0.55f * shine);
                Fill(b, x - 1.5f, y - 0.5f, 3f, 1f, new Color(255, 246, 204) * shine);
                Fill(b, x - 0.5f, y - 1.5f, 1f, 3f, new Color(255, 246, 204) * shine);
            }
        }
    }

    /// <summary>Moon, star, cloud, chick and fish go around over the cradle.</summary>
    private void DrawMobile(SpriteBatch b, Texture2D bits, float age)
    {
        const float x = 160f, y = 9f;
        Fill(b, x - 0.5f, -8f, 1f, 13f, new Color(120, 84, 60));
        void Things(bool isBehind)
        {
            for (int k = 0; k < 5; k++)
            {
                float turn = k * MathF.Tau / 5f + age * 0.00045f;
                if (MathF.Sin(turn) < 0f != isBehind)
                    continue;
                float at = x + 29f * MathF.Cos(turn), top = y + 2.6f * MathF.Sin(turn), long_ = 11f + k * 7 % 5 * 2f, sway = MathF.Sin(age * 0.0017f + k) * 1.2f;
                Fill(b, at, top, 1f, long_, new Color(226, 214, 190) * 0.8f);
                b.Draw(bits, Whole(Spot(at + sway, top + long_ + 6f)), new Rectangle(104 + k * 18, 12, 16, 16), isBehind ? new Color(176, 182, 222) : Color.White, sway * 0.05f, new Vector2(8f, 8f), Px, SpriteEffects.None, 1f);
            }
        }
        Things(isBehind: true);
        b.Draw(bits, Whole(Spot(x - 32f, y - 4f)), Ring, Dim, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        Things(isBehind: false);
    }

    private void DrawCrib(SpriteBatch b, Texture2D bits, float age)
    {
        float side = MathF.Sin(_phase), sway = side * _reach * 8f, lift = sway * sway * 0.022f;
        DuoInk.Soft(b, Spot(CribX + 50f, CribY + 76f), 124f * Px, 18f * Px, new Color(20, 8, 30), 0.5f);
        Vector2 At(float x, float y) => Whole(Spot(CribX + sway + x, CribY - lift + y));
        b.Draw(bits, At(0f, 0f), Back, Dim, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);

        if (_child.Sheet is { Width: >= 88 } sheet)
        {
            // eyes open while they cry, and closed at last
            bool isCrying = !IsAsleep && _good < _need;
            float strength = isCrying ? 1f - _good / (float)_need : 0f, shake = strength > 0.3f ? MathF.Round(MathF.Sin(age * 0.045f) * 0.8f * strength) : 0f, hop = Age - _fussAt < 260 ? 2f : 0f;
            int frame = isCrying ? 1 + (int)(age / 240f) % 2 : 5 + (int)(age / 1500f) % 2;
            b.Draw(sheet, At(28f + shake, 6f - hop), new Rectangle(frame % 4 * 22, frame / 4 * 16, 22, 16), Color.White, 0f, Vector2.Zero, 2f * Px, SpriteEffects.None, 1f);
            for (int i = 0; i < 2 && strength > 0.3f; i++)
            {
                float t = (age / 700f + i * 0.5f) % 1f;
                Fill(b, CribX + sway + 63f + i * 5f, CribY + 24f + t * 9f, 1f, 2f, new Color(170, 224, 255) * (1f - t));
            }
            for (int i = 0; i < 2 && !isCrying; i++)
            {
                float t = (age / 2600f + i * 0.5f) % 1f;
                CloudBits.Draw(b, i == 0 ? CloudBit.Z : CloudBit.ZSmall, Spot(CribX + sway + 72f + MathF.Sin(t * 7f) * 3f, CribY + 4f - t * 20f), Color.White * Math.Min(1f, (1f - t) * 2.4f), Math.Max(2f, Px * 0.75f));
            }
        }
        b.Draw(bits, At(0f, 36f), Front, Color.Lerp(Dim, Color.White, 0.4f), 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);

        if (_step != Beat.Rocks || _sleepAt >= 0)
            return;
        // the rail calls when it is near your hands
        float call = _reach < 0.2f ? 0.55f + 0.35f * MathF.Sin(age * 0.005f) : _isPushed ? 0f : Math.Clamp((side - Near) / (1f - Near) + 0.35f, 0f, 1f) * (side >= Near ? 1f : 0f);
        if (call > 0f)
            DuoInk.Soft(b, Spot(CribX + sway + 97f, CribY + 40f), 44f * Px, 74f * Px, new Color(255, 236, 160), 0.85f * call);
    }

    private void DrawPeople(SpriteBatch b, float age)
    {
        float push = Age - _pushedAt < 420 ? MathF.Sin((float)(Age - _pushedAt) / 420f * MathF.PI) * 6f : 0f;
        Vector2 mine = Spot(YouX - push, Floor);
        DrawShade(b, mine);
        DrawFarmer(b, _me, mine, 3, 0, Matrix.Identity);
        if (_step != Beat.Mate || _mate == null)
            return;
        float t = Math.Clamp((float)Since / 1300f, 0f, 1f);
        Vector2 theirs = Whole(Spot(MathHelper.Lerp(-30f, MateX, Ease(t)), Floor));
        DrawShade(b, theirs);
        DrawNeighbor(b, _mate, null, theirs, 1, t < 1f ? (int)(Since / 150) % 4 : 0);
    }
}
