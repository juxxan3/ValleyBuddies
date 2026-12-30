using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The day their cottage is ready. It is the same house that stands on the farm: the player gives them the key, the door opens for
/// the first time, and next to it goes the mark of the day they grew up.
/// </summary>
internal sealed class KeyRoom : FamilyRoom
{
    private const int Key = 1;

    private enum Beat { Waits, Key, Opens, Mine, Mark, Mate, Door }

    // where the house stands, in squares: its corner, its door, and where everybody is
    private const float HouseX = 40f, Sill = 118f, DoorX = 120f, Floor = 131f, YouX = 168f, MateX = 212f;
    private static readonly Rectangle House = new(0, 0, 80, 112), KeyPiece = new(64, 0, 18, 11);

    private readonly Farmer _owner;
    private readonly GrownChildProfile _profile;
    private readonly NPC _child;
    private readonly NPC? _mate;
    private readonly Action _after;
    private readonly Texture2D _house;

    private Beat _step;
    private double _hopAt = -10000, _openAt = -1, _markAt = -1;

    internal KeyRoom(Farmer owner, GrownChildProfile profile, NPC child, Action after)
    {
        (_owner, _profile, _child, _mate, _after) = (owner, profile, child, owner.getSpouse(), after);
        // the one they live in, as long as it is still a cottage
        Building? theirs = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        _house = theirs?.texture?.Value is { IsDisposed: false } picture && theirs.getSourceRect() == House
            ? picture
            : Game1.content.Load<Texture2D>(GrownChildBuildingCatalogService.VerifiedCottageSkins[0].TextureAsset);
        Arrange();
        Game1.playSound("woodyStep");
        _step = Beat.Waits;
        Read("house.waits", new { childName = profile.DisplayName });
    }

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_step == Beat.Key)
            things.Add(Key);
    }

    protected override Rectangle BoxOf(int id) => id == Key ? Box((int)YouX - 17, (int)Floor - 84, 34, 26) : Rectangle.Empty;

    protected override int Behind(int x, int y) => _step == Beat.Key ? Nothing : Page;

    protected override int Natural => _step == Beat.Key ? Key : Page;

    protected override void Finish() => _after();

    // ------------------------------------------------------------------ as it goes on
    private void Begin(Beat step)
    {
        _step = step;
        Turn();
    }

    private void Say(string key, CloudMood mood)
    {
        _hopAt = Age;
        Speak(_child, key, mood, new Vector2(DoorX, Floor - 63f), -8f,
            new { childName = _profile.DisplayName, parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(_profile, _owner) });
    }

    protected override void Do(int id)
    {
        if (id == Key)
        {
            Begin(Beat.Opens);
            Game1.playSound("dwop");
            return;
        }
        if (Hurry())
            return;
        switch (_step)
        {
            case Beat.Waits:
                Begin(Beat.Key);
                Say("house.key", CloudMood.Sunny);
                break;
            case Beat.Mine when Since > 1200:
                Begin(Beat.Mark);
                (_markAt, _hopAt) = (Age, Age);
                Game1.playSound(OrderBoard.PinCue);
                Game1.playSound(SkyTune.StarCue);
                Burst(Spot(72f, Sill - 14f), CloudBit.Star, 8, 24f);
                Say("house.mark", CloudMood.Love);
                break;
            case Beat.Mark when Since > 1200 && _mate != null:
                Begin(Beat.Mate);
                Speak(_mate, "house.mate", CloudMood.Sunny, new Vector2(MateX, Floor - 60f), 0f, new { childName = _profile.DisplayName });
                break;
            case Beat.Mark or Beat.Mate when Since > 1200:
                Begin(Beat.Door);
                Say("house.door", CloudMood.Love);
                break;
            case Beat.Door when Since > 1200:
                LeaveOnce();
                break;
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving || _step != Beat.Opens)
            return;
        if (_openAt < 0 && Since > 900)
        {
            (_openAt, _hopAt) = (Age, Age + 350);
            Game1.playSound("doorOpen");
            Game1.playSound(SkyTune.StarCue);
            Burst(Spot(DoorX, Sill - 30f), CloudBit.Star, 10, 34f);
        }
        else if (Since > 2100)
        {
            Begin(Beat.Mine);
            Say("house.mine", CloudMood.Love);
        }
    }

    // ------------------------------------------------------------------ how it is drawn
    /// <summary>The light of the hour it is.</summary>
    private static Color Daylight =>
        Game1.isRaining ? new Color(190, 200, 220)
        : Game1.timeOfDay >= Game1.getTrulyDarkTime(Game1.getFarm()) ? new Color(142, 150, 206)
        : Game1.timeOfDay >= Game1.getStartingToGetDarkTime(Game1.getFarm()) - 100 ? new Color(255, 214, 186)
        : Color.White;

    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        Color day = Daylight;
        int season = Math.Clamp(Game1.seasonIndex, 0, 3);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        b.Draw(WardrobeModule.Art("assets/evening/cottage_field.png"), Spot(-80f, -40f), new Rectangle(season % 2 * 480, season / 2 * 260, 480, 260), day, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawHouse(b, age, day);
        if (Game1.isRaining)
        {
            for (int i = 0; i < 46; i++)
            {
                float t = (age / (620f + i % 5 * 60f) + i * 0.173f) % 1f;
                Fill(b, 200f + Hash(i, 3) % 190 - t * 22f, -30f + t * 200f, 1f, 7f, new Color(200, 220, 246) * 0.5f);
            }
        }
        DrawPeople(b, age);
        DrawPage(b, hasMore: true);
        DrawNotes(b);
        DrawSparks(b);
        DrawDark(b);
        if (!IsDone)
            drawMouse(b, false, Over == Key ? DevicePieces.GrabCursor : -1);
    }

    private void DrawHouse(SpriteBatch b, float age, Color day)
    {
        // the door ends seventeen rows over the edge of the porch
        b.Draw(_house, Spot(HouseX, Sill - 190f), House, day, 0f, Vector2.Zero, 2f * Px, SpriteEffects.None, 1f);
        if (_openAt >= 0)
        {
            // it opens to one side, and there was already a light on inside
            float open = Ease(Math.Clamp((float)(Age - _openAt) / 520f, 0f, 1f)), wide = MathF.Round(26f * open);
            Fill(b, 107f, Sill - 52f, wide, 52f, new Color(126, 70, 44));
            Fill(b, 107f, Sill - 52f, wide, 34f, new Color(240, 180, 104));
            Fill(b, 107f, Sill - 52f, wide, 8f, new Color(214, 146, 82));
            Fill(b, 107f, Sill - 18f, wide, 2f, new Color(92, 46, 34));
            if (open >= 1f)
            {
                // a bed made and a lamp, seen from the door
                Fill(b, 121f, Sill - 24f, 12f, 8f, new Color(196, 74, 78));
                Fill(b, 121f, Sill - 27f, 12f, 4f, new Color(248, 236, 214));
                Fill(b, 111f, Sill - 32f, 5f, 5f, new Color(255, 248, 214));
                Fill(b, 113f, Sill - 27f, 1f, 9f, new Color(92, 46, 34));
            }
            float beat = open * (1f + 0.06f * MathF.Sin(age * 0.004f));
            DuoInk.Soft(b, Spot(DoorX, Sill - 24f), 84f * Px, 92f * Px, new Color(255, 214, 130), 0.40f * beat);
            DuoInk.Soft(b, Spot(DoorX, Sill + 14f), 110f * Px, 30f * Px, new Color(255, 220, 140), 0.46f * beat);
        }
        if (_markAt >= 0)
            DrawDate(b, Whole(Spot(103f, Sill - 14f)), DateOf(_profile.GrownOnTotalDay), Pop((Age - _markAt) / 300), 0f);
    }

    private void DrawPeople(SpriteBatch b, float age)
    {
        if (_mate != null)
        {
            Vector2 mate = Whole(Spot(MateX, Floor + 1f));
            DrawShade(b, mate);
            DrawNeighbor(b, _mate, null, mate, 3, 0);
        }

        Vector2 theirs = Spot(DoorX, Floor);
        DrawShade(b, theirs);
        // they look at whoever they talk to, and at their door the first time it opens
        int facing = _step == Beat.Opens && _openAt >= 0 && Since < 1700 ? 0 : _step == Beat.Waits ? 2 : 1;
        DrawNeighbor(b, _child, null, Whole(theirs - new Vector2(0f, HopOf(_hopAt) * Px)), facing, 0);

        bool isHolding = _step <= Beat.Key;
        Vector2 mine = Spot(YouX, Floor + 1f);
        DrawShade(b, mine);
        DrawFarmer(b, _owner, mine, 3, 0, Matrix.Identity, isHolding);
        if (_openAt >= 0 || _step > Beat.Opens)
            return;

        // the key, from one hand to the other
        float t = _step == Beat.Opens ? Math.Clamp((float)Since / 620f, 0f, 1f) : 0f, sway = _step == Beat.Key ? MathF.Round(MathF.Sin(age * 0.005f) * 2f) : 0f;
        Vector2 at = new(MathHelper.Lerp(YouX, DoorX + 14f, Ease(t)), MathHelper.Lerp(Floor - 71f + sway, Floor - 26f, t) - 26f * MathF.Sin(t * MathF.PI));
        DuoInk.Soft(b, Spot(at.X, at.Y), 46f * Px, 36f * Px, new Color(255, 236, 160), _step == Beat.Key ? 0.55f + 0.25f * MathF.Sin(age * 0.005f) : 0.4f);
        b.Draw(Bits, Whole(Spot(at.X, at.Y)), KeyPiece, Color.White, 0f, new Vector2(9f, 5.5f), Px * (Over == Key ? 1.25f : 1f), SpriteEffects.None, 1f);
    }
}
