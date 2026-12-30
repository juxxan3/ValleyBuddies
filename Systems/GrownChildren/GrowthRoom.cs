using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The day a little one grows up. They wait by the board where they are measured, the player puts today's mark, and the seasons
/// go by outside of the window while the marks climb. After it has been chosen what they are like, the room comes back, and
/// there they are, as tall as the last mark.
/// </summary>
internal sealed class GrowthRoom : FamilyRoom
{
    private const int Mark = 1;
    private const double SeasonMs = 1750;

    private enum Beat { Waits, First, Today, Seasons, Light, Grown, Tale, Mate }

    /// <summary>The panes of the window.</summary>
    private static readonly Rectangle Glass = new(20, 18, 68, 58);
    private const float BoardX = 159f, Floor = 129f, YouX = 208f, DoorX = 269f;

    /// <summary>How tall they are in squares: with their first steps, today, and at the end.</summary>
    private const float FirstTall = 26f, TodayTall = 40f, GrownTall = 57f;

    private readonly Farmer _owner;
    private readonly Child? _child;
    private readonly NPC? _mate;
    private readonly string _name;
    private readonly string? _tale;
    private readonly GrownChildProfile? _profile;
    private readonly Texture2D? _grown;
    private readonly Action<GrowthRoom>? _choose;
    private readonly Action? _after;

    private Beat _step;
    private double _markedAt = -1, _hopAt = -10000;
    private int _marks;

    /// <summary>The little one waits by the board.</summary>
    /// <param name="choose">What comes after the light: to choose what they are like.</param>
    internal GrowthRoom(Farmer owner, Child? child, Action<GrowthRoom> choose)
    {
        (_owner, _child, _mate, _choose) = (owner, child, owner.getSpouse(), choose);
        _name = child?.displayName is { Length: > 0 } name ? name : I18n.Get("grown_child.creator.default_name");
        _tale = child != null ? StoryMemory.Of(child).Favorite : null;
        Arrange();
        Game1.playSound("sandyStep");
        Read(Beat.Waits, "waits");
    }

    /// <summary>They have grown up already.</summary>
    internal GrowthRoom(Farmer owner, GrownChildProfile profile, string? tale, Action after)
    {
        (_owner, _profile, _mate, _after, _name, _tale) = (owner, profile, owner.getSpouse(), after, profile.DisplayName, tale);
        _grown = GrownChildSpriteBaker.Instance.CreatePreviewTexture(profile.Appearance, "Growth");
        Arrange();
        Begin(Beat.Grown);
        Game1.playSound("getNewSpecialItem");
    }

    private bool IsAfter => _step >= Beat.Grown;

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_step == Beat.Today && _markedAt < 0)
            things.Add(Mark);
    }

    protected override Rectangle BoxOf(int id) => id == Mark ? Box(92, (int)(Floor - TodayTall) - 14, 84, 28) : Rectangle.Empty;

    protected override int Behind(int x, int y) => _step == Beat.Today ? Nothing : Page;

    protected override int Natural => _step == Beat.Today ? Mark : Page;

    protected override void Finish()
    {
        _after?.Invoke();
        if (_grown is { IsDisposed: false })
            _grown.Dispose();
    }

    // ------------------------------------------------------------------ as it goes on
    private void Begin(Beat step)
    {
        _step = step;
        Turn();
    }

    private void Read(Beat step, string key, object? tokens = null)
    {
        _step = step;
        Read(key, tokens ?? new { childName = _name });
    }

    /// <summary>What the one who is growing up says.</summary>
    private void Say(string key, CloudMood mood, object? tokens = null) =>
        Speak(_child, key, mood, new Vector2(BoardX, Floor - (IsAfter ? GrownTall + 5f : TodayTall + 12f)), 26f, tokens ?? new { childName = _name });

    protected override void Do(int id)
    {
        if (id == Mark)
        {
            _markedAt = Age;
            Hush();
            Game1.playSound(OrderBoard.PinCue);
            Game1.playSound(SkyTune.StarCue);
            Burst(Spot(146f, Floor - TodayTall), CloudBit.Star, 8, 24f);
            Connect();
            return;
        }
        if (Hurry())
            return;
        switch (_step)
        {
            case Beat.Waits:
                Read(Beat.First, "first", new { childName = _name, date = DateOf(Game1.Date.TotalDays - Math.Max(1, (_child?.daysOld.Value ?? 70) - 55)) });
                break;
            case Beat.First:
                Begin(Beat.Today);
                _hopAt = Age;
                Say("today", CloudMood.Sunny);
                break;
            case Beat.Seasons when _marks >= 4:
                Begin(Beat.Light);
                Game1.playSound("breathin");
                break;
            case Beat.Grown when Since > 2400:
                if (_tale != null)
                {
                    Begin(Beat.Tale);
                    Say("tale", CloudMood.Love, new { tale = I18n.Get("story.tale." + _tale) });
                }
                else
                {
                    ComeIn();
                }
                break;
            case Beat.Tale when Since > 1200:
                ComeIn();
                break;
            case Beat.Mate when Since > 2400:
                LeaveOnce();
                break;
        }
    }

    /// <summary>Whoever the player is married to has to see it.</summary>
    private void ComeIn()
    {
        if (_mate == null)
        {
            LeaveOnce();
            return;
        }
        Begin(Beat.Mate);
        Game1.playSound("woodyStep");
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        switch (_step)
        {
            case Beat.Today when _markedAt >= 0 && Age - _markedAt > 1100:
                Read(Beat.Seasons, "seasons");
                break;
            case Beat.Seasons when _marks < 4 && Since > (_marks + 0.75) * SeasonMs:
                _marks++;
                _hopAt = Age;
                Game1.playSound(SkyTune.StarCue);
                Burst(Spot(174f, Floor - TallAt(_marks)), CloudBit.Sparkle, 6, 18f);
                break;
            case Beat.Light when Since > 1500 && EndOnce():
                _choose?.Invoke(this);
                break;
            case Beat.Grown when IsSilent && Since > 1200:
                _hopAt = Age;
                Say("grown", CloudMood.Sunny, new { parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(_profile, _owner) });
                break;
            case Beat.Mate when IsSilent && Since > 1500:
                Speak(_mate, "mate", CloudMood.Love, new Vector2(246f, Floor - 62f), 0f, new { childName = _name });
                break;
        }
    }

    /// <summary>How tall they are once they have so many marks after today's.</summary>
    private static float TallAt(int marks) => MathHelper.Lerp(TodayTall, GrownTall, marks / 4f);

    // ------------------------------------------------------------------ how it is drawn
    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        DrawRoom(b, age);
        DrawPeople(b, age);
        if (_step == Beat.Today)
            DrawWhere(b, age);
        // the light of the morning covers everything while they grow
        float light = _step == Beat.Light ? Ease(Math.Clamp((float)Since / 1200f, 0f, 1f)) : _step == Beat.Grown ? 1f - Ease(Math.Clamp((float)Since / 1300f, 0f, 1f)) : 0f;
        if (light > 0f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), new Color(255, 244, 214) * (0.92f * light));
        DrawPage(b, hasMore: _step != Beat.Seasons || _marks >= 4);
        DrawNotes(b);
        DrawSparks(b);
        if (!IsAfter || IsLeaving)
            DrawDark(b);
        if (!IsDone)
            drawMouse(b, false, Over == Mark ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>The room full of light, behind the page where it is chosen what they are like.</summary>
    internal void DrawBehind(SpriteBatch b)
    {
        if (Game1.uiViewport.Width != width || Game1.uiViewport.Height != height)
            Arrange();
        Age += Game1.currentGameTime?.ElapsedGameTime.TotalMilliseconds ?? 0;
        DrawRoom(b, (float)Age);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), new Color(255, 244, 214) * 0.5f);
    }

    private void DrawRoom(SpriteBatch b, float age)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        // what is seen through the window: from the season it is, all around and back to it
        int now = Math.Clamp(Game1.seasonIndex, 0, 3);
        float turn = _step == Beat.Seasons ? Math.Clamp((float)(Since / SeasonMs), 0f, 4f) : 0f, part = Ease(Math.Clamp((turn - MathF.Floor(turn) - 0.5f) * 2f, 0f, 1f));
        int from = (now + (int)turn) % 4;
        Texture2D views = WardrobeModule.Art("assets/evening/growth_views.png");
        b.Draw(views, Spot(Glass.X, Glass.Y), new Rectangle(from * Glass.Width, 0, Glass.Width, Glass.Height), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (turn > 0f && turn < 4f)
            b.Draw(views, Spot(Glass.X, Glass.Y), new Rectangle((from + 1) % 4 * Glass.Width, 0, Glass.Width, Glass.Height), Color.White * part, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (_step == Beat.Seasons)
            DrawWeather(b, age, from, (from + 1) % 4, turn < 4f ? part : 0f);
        b.Draw(WardrobeModule.Art("assets/evening/growth_room.png"), Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);

        // the sun of that season comes in and falls on the floor
        Color sun = Color.Lerp(SunOf(from), SunOf((from + 1) % 4), turn < 4f ? part : 0f);
        float beat = 1f + 0.05f * MathF.Sin(age * 0.0017f);
        DuoInk.Soft(b, Spot(54f, 46f), 130f * Px, 110f * Px, sun, 0.34f * beat);
        DuoInk.Soft(b, Spot(118f, 132f), 210f * Px, 52f * Px, sun, 0.36f * beat);
        DuoInk.Soft(b, Spot(DoorX + 4f, 45f), 60f * Px, 70f * Px, new Color(255, 214, 140), 0.24f * beat);

        // a drawing of theirs, of the story they liked best
        if (_tale != null)
        {
            PaperSign.DrawCard(b, Px, Box(190, 34, 38, 34));
            StoryCast.Draw(b, _tale, Spot(209f, 62f - (_tale == "bee" ? -4f : 0f)), 0.8f, Px, 0, 0, false, 0.9f);
        }

        DrawLabel(b, FirstTall, DateOf(Game1.Date.TotalDays - Math.Max(1, (_child?.daysOld.Value ?? 70) - 55)), 1f, _step == Beat.First ? 0.5f + 0.5f * MathF.Sin(age * 0.005f) : 0f);
        if (IsAfter || _markedAt >= 0 || _step >= Beat.Seasons)
            DrawLabel(b, TodayTall, DateOf(Game1.Date.TotalDays), _markedAt >= 0 && _step == Beat.Today ? Pop((Age - _markedAt) / 300) : 1f, 0f);
        int count = _step is Beat.Seasons ? _marks : _step > Beat.Seasons ? 4 : 0;
        for (int i = 0; i < count; i++)
        {
            float open = i == _marks - 1 && _step == Beat.Seasons ? Pop((Age - _hopAt) / 300) : 1f;
            // on the other side of the board, so that the dates can always be read
            b.Draw(Bits, Whole(Spot(170f, Floor - TallAt(i + 1))), new Rectangle(i * 24, 16, 22, 9), Color.White, 0f, new Vector2(0f, 4.5f), Px * open, SpriteEffects.FlipHorizontally, 1f);
        }
    }

    private static Color SunOf(int season) => season switch { 0 => new Color(255, 216, 190), 1 => new Color(255, 236, 160), 2 => new Color(255, 196, 120), _ => new Color(206, 224, 255) };

    /// <summary>Petals, leaves or snow, only behind the glass.</summary>
    private void DrawWeather(SpriteBatch b, float age, int from, int to, float part)
    {
        for (int i = 0; i < 12; i++)
        {
            float t = (age / (2300f + i % 4 * 420f) + i * 0.137f) % 1f, x = (Hash(i, 3) % 68 + MathF.Sin(t * 6f + i) * 5f + 68f) % 66f;
            void Put(int season, float strength)
            {
                Color? tint = season switch { 0 => new Color(255, 190, 206), 2 => new Color(224, 130, 50), 3 => Color.White, _ => null };
                if (tint is { } color && strength > 0.02f)
                    Fill(b, Glass.X + x, Glass.Y + t * 56f, 2f, season == 3 ? 2f : 1f, color * strength);
            }
            Put(from, 1f - part);
            Put(to, part);
        }
    }

    private void DrawLabel(SpriteBatch b, float tall, string words, float open, float glow)
    {
        DrawDate(b, Whole(Spot(148f, Floor - tall)), words, open, glow);
        // the line on the board
        if (open > 0f)
            Fill(b, 148f, Floor - tall, 22f, 1f, new Color(86, 42, 32));
    }

    /// <summary>Where today's label goes: a little above their head.</summary>
    private void DrawWhere(SpriteBatch b, float age)
    {
        if (_markedAt >= 0)
            return;
        float beat = 0.5f + 0.5f * MathF.Sin(age * 0.005f);
        Vector2 tip = Whole(Spot(148f, Floor - TodayTall));
        DuoInk.Soft(b, tip - new Vector2(30f * Px, 0f), 92f * Px, 44f * Px, new Color(255, 236, 160), 0.35f + 0.35f * beat);
        // it is in the hand of whoever plays, and falls into its place when that hand is near
        Vector2 hand = Over == Mark || Mouse.X < 0 ? tip + new Vector2(0f, -MathF.Round(beat * 2f) * Px) : new Vector2(Mouse.X, Mouse.Y) + new Vector2(30f, 4f) * Px;
        DrawDate(b, hand, DateOf(Game1.Date.TotalDays), 1f, 0f, 0.9f);
    }

    private void DrawPeople(SpriteBatch b, float age)
    {
        Vector2 feet = Spot(BoardX, Floor);
        DrawShade(b, feet);
        float hop = HopOf(_hopAt) * Px;
        if (IsAfter)
        {
            if (_grown is { IsDisposed: false })
                b.Draw(_grown, Whole(feet - new Vector2(0f, hop)), new Rectangle(0, 0, 16, 32), Color.White, 0f, new Vector2(8f, 32f), 2f * Px, SpriteEffects.None, 1f);
        }
        else
        {
            Texture2D sheet = _child?.Sprite?.Texture is { IsDisposed: false } theirs ? theirs : Game1.content.Load<Texture2D>("Characters\\Toddler");
            // they cannot keep still while they are being measured
            bool isThrilled = _step is Beat.Waits && Since < 1500 || _step == Beat.Today && (Since < 900 || _markedAt >= 0) || Age - _hopAt < 700;
            int frame = isThrilled ? 16 + new[] { 0, 1, 2, 3, 2, 1 }[(int)(age / 110f) % 6] : 0;
            float tall = _step >= Beat.Seasons ? TallAt(_marks) / TodayTall : 1f;
            b.Draw(sheet, Whole(feet - new Vector2(0f, hop)), new Rectangle(frame % 4 * 16, frame / 4 * 32, 16, 32), Color.White, 0f, new Vector2(8f, 32f), 2f * Px * tall, SpriteEffects.None, 1f);
        }

        Vector2 mine = Spot(YouX, Floor + 3f);
        DrawShade(b, mine);
        DrawFarmer(b, _owner, mine, 3, 0, Matrix.Identity, isCarrying: _step == Beat.Today && _markedAt >= 0);

        if (_step != Beat.Mate || _mate == null)
            return;
        float t = Math.Clamp((float)Since / 1300f, 0f, 1f);
        Vector2 theirsAt = Whole(Spot(MathHelper.Lerp(DoorX, 246f, Ease(t)), MathHelper.Lerp(121f, Floor + 1f, Ease(t))));
        DrawShade(b, theirsAt);
        DrawNeighbor(b, _mate, null, theirsAt, 3, t < 1f ? (int)(Since / 150) % 4 : 0, Math.Min(1f, t * 4f));
    }
}
