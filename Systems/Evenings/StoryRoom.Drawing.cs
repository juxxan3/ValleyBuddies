using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>How the room of the little one is drawn: the bed with the two of you and the book, the cards and the page.</summary>
internal sealed partial class StoryRoom
{
    private const float KidX = 288f, KidFeet = 160f, YouX = 240f, YouFeet = 171f;
    private static readonly Color MoonLight = new(190, 206, 255), Veil = new(14, 10, 48), Gold = new(255, 214, 96);

    private float _asleep;

    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        _asleep = _turn < Turn.Asleep ? 0f : _turn > Turn.Asleep ? 1f : Ease(Math.Clamp((float)Since / 1400f, 0f, 1f));
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        b.Draw(WardrobeModule.Art("assets/evening/nursery.png"), Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Veil * (0.30f + 0.24f * _asleep));

        DrawPeople(b, age);
        b.Draw(WardrobeModule.Art("assets/evening/nursery_quilt.png"), Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawBook(b, age);
        DrawNightLight(b, age);
        DrawStage(b, age);
        DrawMate(b);
        if (IsQuestion)
            DrawCards(b);
        else if (_turn < Turn.Asleep)
            DrawPage(b, age);
        DrawNotes(b);
        DrawSparks(b);
        DrawDark(b);
        if (!_isDone)
            drawMouse(b, false, Over != Nothing && Over != Page ? DevicePieces.GrabCursor : -1);
    }

    // ------------------------------------------------------------------ in bed
    private void DrawPeople(SpriteBatch b, float age)
    {
        float breath = MathF.Round(MathF.Sin(age * 0.0018f) * 0.7f);
        // whoever reads nods with the words
        bool isReading = !IsQuestion && _turn < Turn.Asleep && !IsRead;
        DrawFarmer(b, _me, Spot(YouX, YouFeet + (isReading ? MathF.Round(MathF.Sin(age * 0.011f) * 0.8f) : breath)), 2, 0, Matrix.Identity);

        if (_child.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        bool isThrilled = _turn is Turn.Event or Turn.End && Since < 1700 || IsQuestion && Since < 700;
        int frame = _asleep > 0.5f ? 23 : isThrilled ? 16 + new[] { 0, 1, 2, 3, 2, 1 }[(int)(age / 110f) % 6] : 0;
        float hop = isThrilled ? MathF.Abs(MathF.Sin(age * 0.012f)) * 3f : 0f;
        Vector2 at = Whole(Spot(KidX, KidFeet - MathF.Round(hop) + breath - 3f * _asleep));
        b.Draw(sheet, at, new Rectangle(frame % 4 * 16, frame / 4 * 32, 16, 32), Color.White, 0.16f * _asleep, new Vector2(8f, 32f), 2f * Px, SpriteEffects.None, 1f);
        if (_asleep < 0.9f)
            return;
        for (int i = 0; i < 2; i++)
        {
            float t = (float)((Age / 2600 + i * 0.5) % 1);
            CloudBits.Draw(b, i == 0 ? CloudBit.Z : CloudBit.ZSmall, Spot(KidX + 14f + MathF.Sin(t * 7f) * 3f, 122f - t * 20f), Color.White * Math.Min(1f, (1f - t) * 2.4f), Math.Max(2f, Px * 0.75f));
        }
    }

    /// <summary>The story leaves the book as puffs, and gets to the cloud.</summary>
    private void DrawBook(SpriteBatch b, float age)
    {
        float lift = 1f - _asleep;
        if (lift <= 0f)
            return;
        Piece(b, BookPiece, Spot(264f, 164f + 10f * _asleep), Px, 0f, lift);
        DuoInk.Soft(b, Spot(264f, 150f), 60f * Px, 40f * Px, new Color(255, 236, 190), 0.35f * lift);
        if (_turn == Turn.Who)
            return;
        for (int i = 0; i < 5; i++)
        {
            float t = (age / 2600f + i * 0.2f) % 1f;
            var way = Vector2.Lerp(new Vector2(258f, 146f), new Vector2(206f, 104f), t) + new Vector2(MathF.Sin(t * 9f + i) * 3f, -12f * MathF.Sin(t * MathF.PI));
            CloudBits.Draw(b, i % 2 == 0 ? CloudBit.Puff : CloudBit.Sparkle, Spot(way.X, way.Y), Color.White * (MathF.Sin(t * MathF.PI) * 0.9f * lift), Math.Max(2f, Px * (0.5f + 0.35f * t)));
        }
    }

    /// <summary>The moon that hangs from the ceiling stays lit all night.</summary>
    private void DrawNightLight(SpriteBatch b, float age)
    {
        float beat = 1f + 0.04f * MathF.Sin(age * 0.0021f);
        DuoInk.Soft(b, Spot(300f, 36f), 60f * Px, 60f * Px, new Color(255, 236, 180), 0.60f * beat);
        DuoInk.Soft(b, Spot(294f, 60f), 230f * Px, 210f * Px, new Color(255, 214, 150), 0.30f * beat * (1f - 0.35f * _asleep));
        if (_stage > 0f)
            DuoInk.Soft(b, Spot(104f, 60f), 330f * Px, 230f * Px, MoonLight, 0.22f * _stage);
    }

    private void DrawMate(SpriteBatch b)
    {
        if (_turn != Turn.Door || _mate == null)
            return;
        float t = Math.Clamp((float)Since / 1300f, 0f, 1f);
        Vector2 feet = Whole(Spot(MathHelper.Lerp(96f, 166f, Ease(t)), 177f));
        DrawShade(b, feet);
        DrawNeighbor(b, _mate, null, feet, 1, t < 1f ? (int)(Since / 150) % 4 : 0, Math.Min(1f, t * 3f));
    }

    // ------------------------------------------------------------------ what can be chosen
    private void DrawCards(SpriteBatch b)
    {
        string group = _turn switch { Turn.Who => "hero", Turn.Where => "place", Turn.What => "event", _ => "reply" };
        for (int i = 0; i < _choices.Length; i++)
        {
            float open = Ease(Math.Clamp((float)(Since - CardsAfter - i * 80) / 280f, 0f, 1f));
            if (open <= 0f)
                continue;
            int id = Choice + i;
            float swell = SwellOf(id);
            Rectangle card = BoxOf(id);
            card.Offset(0, (int)MathF.Round((1f - open) * 26f - swell * 2f) * Px);
            PaperSign.DrawCard(b, Px, card);
            var inside = new Rectangle(card.X + 4 * Px, card.Y + 3 * Px, card.Width - 8 * Px, card.Height - 7 * Px);
            DrawCardPicture(b, _choices[i], inside, swell);
            if (swell > 0.02f)
                b.Draw(Game1.staminaRect, inside, DuoInk.Glow(Gold, 0.16f * swell));
            DrawUnder(b, id, I18n.Get($"story.{group}.{_choices[i]}.label"), _choices.Length == 3 ? 60 : 40, open, isOnTag: true);
        }
    }

    // ------------------------------------------------------------------ the page
    private void DrawPage(SpriteBatch b, float age)
    {
        float open = Ease(Math.Clamp((float)Since / 200f, 0f, 1f));
        Rectangle card = Box(6, 121, 194, 46);
        PaperSign.DrawCard(b, Px, card);
        Words(_text, 164).Draw(b, new Vector2(card.Center.X, card.Center.Y - Px * 0.5f), PaperSign.Ink * open, Letters);
        if (!IsRead)
            return;
        // the corner of the page moves: there is more
        float nod = MathF.Round(MathF.Abs(MathF.Sin(age * 0.004f)) * 2f);
        for (int i = 0; i < 4; i++)
            Fill(b, 189f + i + nod, 157f + i, 1f, 7f - 2f * i, PaperSign.Pale);
    }

    private void DrawNotes(SpriteBatch b)
    {
        void Put(CloudNote? note, bool isOld)
        {
            if (note == null || isOld && note.IsGone(Now))
                return;
            float half = note.Height / (2f * Px), wide = note.Width / (2f * Px);
            bool isMate = _turn == Turn.Door && _isMateHeard && !isOld;
            // the little one speaks over the bed; whoever comes in, over their own head
            Vector2 middle = isMate ? Spot(Math.Max(wide + 4f, 120f), 100f - half) : Spot(Math.Min(262f, 316f - wide), Math.Max(half + 5f, 98f - half));
            note.Draw(b, middle, isOld ? null : isMate ? Spot(168f, 114f) : Spot(KidX - 4f, 118f), Now);
        }
        Put(_old, isOld: true);
        Put(_note, isOld: false);
    }
}
