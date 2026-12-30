using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// The first steps, from one parent to the other: when the little one leans to a side, the player holds them on that side. If
/// nobody does, they sit down on the floor, laugh and try again.
/// </summary>
internal sealed class StepsRoom : FamilyRoom
{
    private const int LeftSide = 1, RightSide = 2, Many = 7;
    private const float Floor = 131f, FromX = 92f, ToX = 214f, YouX = 238f, MateX = 66f;
    private const double LeanMs = 1900, StepMs = 520, SatMs = 1500;
    private static readonly Rectangle Glass = new(20, 18, 68, 58);

    private enum Beat { Waits, Calls, Leans, Steps, Sits, Arrives, Mate, Mark }

    private readonly Farmer _me;
    private readonly Little _child;
    private readonly NPC? _mate;
    private readonly Action _after;
    private readonly object _names;

    private Beat _step;
    private int _done, _side, _falls;
    private bool _isThere;
    private double _hopAt = -10000, _markAt = -1;

    /// <param name="after">Once they have arrived.</param>
    internal StepsRoom(Farmer me, Little child, NPC? mate, Action after)
    {
        (_me, _child, _mate, _after) = (me, child, mate, after);
        _names = new { childName = child.Name, npcName = mate?.displayName ?? string.Empty };
        Arrange();
        _step = Beat.Waits;
        Read(mate != null ? "steps.waits" : "steps.waits.alone", _names);
    }

    private float ChildX => MathHelper.Lerp(FromX, ToX, (_done + (_step == Beat.Steps ? Ease(Math.Clamp((float)(Since / StepMs), 0f, 1f)) : 0f)) / Many);

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_step != Beat.Leans)
            return;
        things.Add(LeftSide);
        things.Add(RightSide);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        LeftSide => Box((int)ChildX - 50, (int)Floor - 50, 48, 56),
        RightSide => Box((int)ChildX + 2, (int)Floor - 50, 48, 56),
        _ => Rectangle.Empty
    };

    protected override int Behind(int x, int y) => _step is Beat.Leans or Beat.Steps or Beat.Sits ? Nothing : Page;

    protected override int Natural => _step == Beat.Leans ? RightSide : Page;

    protected override void Finish()
    {
        if (_isThere)
            _after();
    }

    // ------------------------------------------------------------------ as it goes on
    private void Begin(Beat step)
    {
        _step = step;
        Turn();
    }

    private void Lean()
    {
        // never three times in a row to the same side
        int next = Hash(_done * 7 + 3, Game1.Date.TotalDays) % 2 == 0 ? -1 : 1;
        _side = _done % 3 == 2 ? -_side : next;
        if (_side == 0)
            _side = 1;
        Begin(Beat.Leans);
        if (_done == 0 && _falls == 0)
            Speak(null, "steps.how", CloudMood.Sunny, new Vector2(YouX, Floor - 60f), -40f, _names);
        Game1.playSound("dwop");
    }

    protected override void Do(int id)
    {
        if (id is LeftSide or RightSide)
        {
            if (_step != Beat.Leans)
                return;
            if (id == LeftSide != _side < 0)
            {
                Shake(id);
                Game1.playSound("shwip");
                return;
            }
            Game1.playSound("woodyStep");
            SkyTune.Sing(new[] { 0, 2, 4, 5, 7, 9, 12 }[Math.Min(_done, 6)], 0.6f);
            Burst(Spot(ChildX + _side * 14f, Floor - 24f), CloudBit.Sparkle, 5, 12f);
            Begin(Beat.Steps);
            return;
        }
        if (Hurry())
            return;
        switch (_step)
        {
            case Beat.Waits:
                Begin(Beat.Calls);
                _hopAt = Age;
                Speak(null, "steps.call", CloudMood.Love, new Vector2(YouX, Floor - 60f), -20f, _names);
                Game1.playSound("dwop");
                break;
            case Beat.Arrives when Since > 1500 && _mate != null:
                Begin(Beat.Mate);
                Speak(_mate, "steps.mate", CloudMood.Sunny, new Vector2(MateX, Floor - 60f), 34f, _names);
                break;
            case Beat.Arrives or Beat.Mate when Since > 1500:
                Begin(Beat.Mark);
                _markAt = Age;
                Game1.playSound(OrderBoard.PinCue);
                Game1.playSound(SkyTune.StarCue);
                Burst(Spot(150f, Floor - 28f), CloudBit.Star, 8, 24f);
                Read("steps.mark", _names);
                break;
            case Beat.Mark:
                LeaveOnce();
                break;
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        switch (_step)
        {
            case Beat.Calls when Since > 1700:
                Lean();
                break;
            case Beat.Leans when Since > LeanMs + (_done == 0 ? 2600 : 0):
                _falls++;
                Begin(Beat.Sits);
                Game1.playSound("thudStep");
                Burst(Spot(ChildX, Floor - 4f), CloudBit.Puff, 6, 16f);
                Speak(null, _falls % 2 == 1 ? "steps.sits.v1" : "steps.sits.v2", CloudMood.Sunny, new Vector2(ChildX, Floor - 40f), 0f, _names);
                break;
            case Beat.Sits when Since > SatMs + 700:
                Lean();
                break;
            case Beat.Steps when Since > StepMs:
                _done++;
                if (_done < Many)
                {
                    Lean();
                    break;
                }
                _isThere = true;
                Begin(Beat.Arrives);
                _hopAt = Age;
                Game1.playSound("newArtifact");
                Burst(Spot(ToX + 6f, Floor - 30f), CloudBit.Heart, 12, 38f);
                Speak(null, "steps.arrive", CloudMood.Love, new Vector2(YouX, Floor - 60f), -30f, _names);
                break;
        }
    }

    // ------------------------------------------------------------------ how it is drawn
    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        b.Draw(WardrobeModule.Art("assets/evening/growth_views.png"), Spot(Glass.X, Glass.Y), new Rectangle(Math.Clamp(Game1.seasonIndex, 0, 3) * Glass.Width, 0, Glass.Width, Glass.Height), Game1.isRaining ? new Color(170, 186, 214) : Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(WardrobeModule.Art("assets/evening/growth_room.png"), Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DuoInk.Soft(b, Spot(54f, 46f), 130f * Px, 110f * Px, new Color(255, 232, 170), 0.3f);
        if (_markAt >= 0)
        {
            DrawDate(b, Whole(Spot(148f, Floor - 28f)), DateOf(Game1.Date.TotalDays), Pop((Age - _markAt) / 300), 0.6f);
            Fill(b, 148f, Floor - 28f, 22f, 1f, new Color(86, 42, 32));
        }

        if (_mate != null)
        {
            Vector2 theirs = Whole(Spot(MateX, Floor + 2f));
            DrawShade(b, theirs);
            DrawNeighbor(b, _mate, null, theirs, 1, 0);
        }
        Vector2 mine = Spot(YouX, Floor + 3f);
        DrawShade(b, mine);
        DrawChild(b, age);
        DrawFarmer(b, _me, Whole(mine - new Vector2(0f, HopOf(_hopAt) * Px)), 3, 0, Matrix.Identity, isCarrying: _step is Beat.Calls or Beat.Leans or Beat.Steps or Beat.Sits && (int)(age / 420f) % 4 == 0);

        if (_step == Beat.Leans)
            DrawHelp(b, age);
        DrawPage(b, hasMore: true);
        DrawNotes(b);
        DrawSparks(b);
        DrawDark(b);
        if (!IsDone)
            drawMouse(b, false, Over is LeftSide or RightSide ? DevicePieces.GrabCursor : -1);
    }

    private void DrawChild(SpriteBatch b, float age)
    {
        Texture2D sheet = _child.Sheet is { Width: 64 } theirs ? theirs : Game1.content.Load<Texture2D>("Characters\\Toddler");
        float x = ChildX, turn = 0f, hop = 0f;
        int frame = 4;
        switch (_step)
        {
            case Beat.Leans:
                // more and more to that side
                float t = Math.Clamp((float)(Since / (LeanMs + (_done == 0 ? 2600 : 0))), 0f, 1f);
                turn = _side * (0.10f + 0.30f * t) + 0.03f * MathF.Sin(age * 0.02f);
                break;
            case Beat.Steps:
                frame = 4 + (int)(Since / (StepMs / 4)) % 4;
                break;
            case Beat.Sits:
                frame = Since < SatMs ? 22 : 21;
                break;
            case Beat.Arrives or Beat.Mate or Beat.Mark:
                frame = _step == Beat.Arrives && Since < 1400 ? 16 + new[] { 0, 1, 2, 3, 2, 1 }[(int)(age / 110f) % 6] : 4;
                hop = HopOf(_hopAt);
                break;
            case Beat.Waits:
                frame = 16 + new[] { 0, 1, 2, 1 }[(int)(age / 260f) % 4];
                break;
        }
        Vector2 feet = Spot(x, Floor + 1f);
        DrawShade(b, feet);
        b.Draw(sheet, Whole(feet - new Vector2(0f, hop * Px)), new Rectangle(frame % 4 * 16, frame / 4 * 32, 16, 32), Color.White, turn, new Vector2(8f, 31f), 2f * Px, SpriteEffects.None, 1f);
    }

    /// <summary>A little cloud on each side; the one that is needed swells and shines.</summary>
    private void DrawHelp(SpriteBatch b, float age)
    {
        foreach (int id in new[] { LeftSide, RightSide })
        {
            int side = id == LeftSide ? -1 : 1;
            bool isNeeded = side == _side;
            float beat = 0.5f + 0.5f * MathF.Sin(age * 0.009f), size = isNeeded ? 1.5f + 0.3f * beat : 0.9f;
            Vector2 at = Spot(ChildX + side * 25f + ShakeOf(id) / Px, Floor - 24f);
            if (isNeeded)
                DuoInk.Soft(b, at, 46f * Px, 46f * Px, new Color(255, 236, 160), 0.6f + 0.3f * beat);
            CloudBits.Draw(b, CloudBit.Puff, at, Color.White * (isNeeded ? 1f : 0.55f), size * Px * (1f + 0.2f * SwellOf(id)));
        }
    }
}
