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

/// <summary>How the bedroom is drawn: the night through the window, the room, whoever is by your side, the quilt and the lamp.</summary>
internal sealed partial class PillowRoom
{
    private static readonly Rectangle Glass = new(12, 12, 74, 54), DrawingPiece = new(0, 0, 30, 24), RoosterPiece = new(32, 0, 20, 20), StarPiece = new(54, 0, 20, 20);
    private static readonly Color LampLight = new(255, 196, 118), Veil = new(14, 10, 48), Gold = new(255, 214, 96);
    private const float FaceX = 168f, FaceY = 15f;

    private static Texture2D Bits => WardrobeModule.Art(EveningModule.BitsAsset);

    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawValley(b, Glass, Glass.X - 50f, Glass.X - 62f, Glass.Bottom + 6f, age);
        DrawShootingStar(b);
        b.Draw(WardrobeModule.Art("assets/evening/bedroom.png"), Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (_child != null)
        {
            // on the wall there is whoever was in the last story, or the family
            int hero = _tale == null ? -1 : Array.IndexOf(StoryShelf.Heroes, _tale);
            Put(b, hero < 0 ? Bits : WardrobeModule.Art("assets/evening/drawings.png"), hero < 0 ? DrawingPiece : new Rectangle(hero % 5 * 30, hero / 5 * 24, 30, 24), 153f, 12f);
        }
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Veil * 0.44f);
        DrawHoverLight(b);

        DrawMate(b, age);
        b.Draw(WardrobeModule.Art("assets/evening/quilt.png"), Whole(Spot(-80f + TugNow(), -40f)), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawPet(b);
        DrawLamp(b, age);
        DrawTopics(b);
        DrawChoices(b);
        DrawNote(b);
        DrawSparks(b);
        if (_isLampOff)
        {
            float gone = Math.Clamp((float)(Age - _saidAt) / 700f, 0f, 1f);
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), new Color(10, 8, 34) * (0.72f * gone));
            _note?.Draw(b, NoteAt(), Mouth, Now);
        }
        DrawDark(b);
        if (!_isLampOff)
            drawMouse(b, false, Over != Nothing && Over != Page ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>What is pointed at shines a little.</summary>
    private void DrawHoverLight(SpriteBatch b)
    {
        foreach (int id in new[] { Window, Photo, Drawing, Books, Face, Quilt, Lamp, Paws })
        {
            float swell = SwellOf(id);
            if (swell < 0.02f)
                continue;
            Rectangle box = BoxOf(id);
            DuoInk.Soft(b, box.Center.ToVector2(), box.Width * 1.7f, box.Height * 1.7f, Gold, 0.4f * swell);
        }
    }

    // ------------------------------------------------------------------ whoever is by your side
    private Vector2 Mouth => Spot(FaceX + 34f, FaceY + 86f);

    private void DrawMate(SpriteBatch b, float age)
    {
        double since = Age - _saidAt, kiss = Age - _kissAt;
        float breath = MathF.Sin(age * 0.0017f) * 0.8f, hop = since < 260 ? MathF.Sin((float)since / 260f * MathF.PI) * 2f : 0f, near = kiss < 900 ? MathF.Sin((float)kiss / 900f * MathF.PI) * 7f : 0f;
        Vector2 at = Spot(FaceX - near, FaceY + breath - hop + near * 0.4f);
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
        if (_mate.Portrait is { IsDisposed: false } portrait)
            b.Draw(portrait, at, CloudMedallion.FaceOf(portrait, _look), Color.White, 0f, Vector2.Zero, 2f * Px, SpriteEffects.None, 1f);
        else if (_mate.Sprite?.Texture is { IsDisposed: false } figure)
            b.Draw(figure, Spot(FaceX + 16f, FaceY + 10f), new Rectangle(0, 0, 16, 20), Color.White, 0f, Vector2.Zero, 6f * Px, SpriteEffects.None, 1f);
    }

    /// <summary>You pull, they pull back, and in the end it stays where it was.</summary>
    private float TugNow()
    {
        double since = Age - _tugAt;
        if (since is < 0 or > 1500)
            return 0f;
        float t = (float)since;
        return t < 260f ? -16f * Ease(t / 260f) : t < 620f ? -16f : t < 860f ? MathHelper.Lerp(-16f, 12f, Ease((t - 620f) / 240f)) : MathHelper.Lerp(12f, 0f, Ease(Math.Min(1f, (t - 860f) / 500f)));
    }

    private void DrawPet(SpriteBatch b)
    {
        const int nap = 28;
        if (_pet?.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        int wide = _pet.Sprite.SpriteWidth, tall = _pet.Sprite.SpriteHeight;
        if (((nap + 1) / (sheet.Width / wide) + 1) * tall > sheet.Height)
            return;
        float x = 238f + TugNow() * 0.4f;
        DuoInk.Soft(b, Spot(x, 171f), 70f * Px, 16f * Px, new Color(40, 24, 60), 0.0f);
        b.Draw(Game1.shadowTexture, Spot(x, 170f), null, Color.White * 0.5f, 0f, new Vector2(Game1.shadowTexture.Bounds.Center.X, Game1.shadowTexture.Bounds.Center.Y), new Vector2(4.2f, 2.2f) * Px, SpriteEffects.None, 1f);
        b.Draw(sheet, Spot(x, 175f - MathF.Round(SwellOf(Paws))), Game1.getSourceRectForStandardTileSheet(sheet, nap + (int)(Age / 1000) % 2, wide, tall), Color.White, 0f, new Vector2(wide / 2f, tall), 2f * Px, SpriteEffects.None, 1f);
        for (int i = 0; i < 2; i++)
        {
            float t = (float)((Age / 2600 + i * 0.5) % 1);
            CloudBits.Draw(b, i == 0 ? CloudBit.Z : CloudBit.ZSmall, Spot(x + 20f + MathF.Sin(t * 7f) * 3f, 150f - t * 17f), Color.White * Math.Min(1f, (1f - t) * 2.4f), Math.Max(2f, Px * 0.75f));
        }
    }

    // ------------------------------------------------------------------ light
    private void DrawLamp(SpriteBatch b, float age)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Veil * 0.16f);
        float lit = _isLampOff ? 1f - Math.Clamp((float)(Age - _saidAt) / 180f, 0f, 1f) : 1f, beat = 1f + 0.03f * MathF.Sin(age * 0.004f) * MathF.Sin(age * 0.0023f + 1f);
        if (lit > 0f)
        {
            DuoInk.Soft(b, Spot(306f, 70f), 340f * Px, 260f * Px, LampLight, 0.34f * lit * beat);
            DuoInk.Soft(b, Spot(306f, 66f), 120f * Px, 100f * Px, LampLight, 0.42f * lit * beat);
            DuoInk.Soft(b, Spot(306f, 66f), 38f * Px, 34f * Px, new Color(255, 236, 190), (0.5f + 0.3f * SwellOf(Lamp)) * lit);
        }
        if (!Valley.IsRaining && Valley.Night > 0.5f)
            DuoInk.Soft(b, Spot(56f, 90f), 200f * Px, 190f * Px, new Color(110, 140, 230), 0.20f + 0.14f * (1f - lit));
    }

    private void DrawShootingStar(SpriteBatch b)
    {
        double since = Age - _starAt;
        if (since is < 0 or > 900)
            return;
        float t = (float)since / 900f;
        for (int i = 0; i < 16; i++)
        {
            float back = t - i * 0.012f;
            if (back is > 0f and < 1f)
                Fill(b, Glass.X + 6f + back * 60f, Glass.Y + 4f + back * 22f, 1f, 1f, DuoInk.Glow(Color.White, (1f - i / 16f) * MathF.Sin(t * MathF.PI)));
        }
    }

    // ------------------------------------------------------------------ what can be said
    private static readonly string[] TopicKeys = { "pillow.topic.day", "pillow.topic.you", "pillow.topic.tomorrow", "pillow.topic.hint" };

    private void DrawTopics(SpriteBatch b)
    {
        if (_isLampOff || _choices.Count > 0 || _toSay.Count > 0)
            return;
        for (int i = 0; i < Topics; i++)
        {
            int id = Topic + i;
            float open = Ease(Math.Clamp((float)(Age - 260 - i * 70) / 300f, 0f, 1f));
            if (open <= 0f)
                continue;
            bool isSpent = _done[i] && i != Star;
            Color tint = isSpent ? new Color(176, 160, 176) : Color.White;
            (Vector2 middle, float size) = DrawRound(b, id, open, tint);
            switch (i)
            {
                case TheirDay when _mate.Sprite?.Texture is { IsDisposed: false } sheet:
                    // only their head
                    int wide = _mate.Sprite.SpriteWidth, first = Math.Max(0, _mate.Sprite.SpriteHeight - 32) + 1;
                    b.Draw(sheet, Whole(middle + new Vector2(0f, 1f) * size), new Rectangle((wide - 16) / 2, first, 16, 15), tint * open, 0f, new Vector2(8f, 8f), size, SpriteEffects.None, 1f);
                    break;
                case YourDay:
                    float small = MathF.Max(1f, size * 0.98f);
                    _me.FarmerRenderer.drawMiniPortrat(b, Whole(middle - new Vector2(8f, 8f) * small), 1f, small, 2, _me, open);
                    break;
                case Next:
                    b.Draw(Bits, Whole(middle), RoosterPiece, tint * open, 0f, new Vector2(10f, 10f), size * 0.95f, SpriteEffects.None, 1f);
                    break;
                case Star:
                    b.Draw(Bits, Whole(middle), StarPiece, tint * open, MathF.Sin((float)Age * 0.002f) * 0.08f, new Vector2(10f, 10f), size * 0.95f, SpriteEffects.None, 1f);
                    break;
            }
            if (isSpent)
                CloudBits.Draw(b, CloudBit.Check, middle + new Vector2(9f, -9f) * size, Color.White * open, Math.Max(2f, Px * 0.9f));
            DrawUnder(b, id, I18n.Get(TopicKeys[i], Tokens), 40, open, isOnTag: true);
        }
    }

    private void DrawChoices(SpriteBatch b)
    {
        for (int i = 0; i < _choices.Count; i++)
        {
            float open = Ease(Math.Clamp((float)(Age - _choicesAt - 240 - i * 60) / 220f, 0f, 1f));
            if (open <= 0f)
                continue;
            Rectangle box = BoxOf(Answer + i);
            float swell = SwellOf(Answer + i);
            box.Offset((int)((1f - open) * -60f * Px + MathF.Round(swell * 3f) * Px), 0);
            Clouds.CloudText words = Words(_choices[i].Text, 164);
            PaperSign.DrawCard(b, Px, box);
            if (swell > 0.02f)
                b.Draw(Game1.staminaRect, new Rectangle(box.X + 2 * Px, box.Y + Px, box.Width - 4 * Px, box.Height - 3 * Px), new Color(255, 214, 96) * (0.35f * swell));
            words.Draw(b, new Vector2(box.Center.X, box.Center.Y - Px * 0.5f), PaperSign.Ink * open);
        }
    }

    private Vector2 NoteAt()
    {
        float foot = _isLampOff ? 150f : _choices.Count > 0 ? 174f - _choices.Count * StripTall : 131f;
        float half = (_note?.Height ?? 0) / (2f * Px), wide = (_note?.Width ?? 0) / (2f * Px);
        return Spot(Math.Max(wide + 5f, 92f), Math.Max(half + 5f, foot - half - 5f));
    }

    private void DrawNote(SpriteBatch b)
    {
        if (_isLampOff)
            return;
        if (_old is { } old && !old.IsGone(Now))
            old.Draw(b, NoteAt(), null, Now);
        _note?.Draw(b, NoteAt(), Mouth, Now);
    }
}
