using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What is seen from the painted rooms through the holes of their walls: the valley of this very hour, with its weather and
/// its season, somebody at home on the hills and smoke coming out of the chimney.
/// </summary>
internal abstract partial class PaintedRoom
{
    /// <summary>The size of the painted valley, in squares.</summary>
    protected const int ViewWide = 184, ViewTall = 88;

    private static readonly Color HomeLight = new(255, 196, 118);

    /// <summary>How it is out there; it has to be asked for with <see cref="SeeValley"/> now and then.</summary>
    protected Outside Valley;

    protected void SeeValley() => Valley = Outside.Look();

    /// <summary>A piece by its corner, in squares of the room.</summary>
    protected void Put(SpriteBatch b, Texture2D sheet, Rectangle piece, float x, float y, Color? tint = null, SpriteEffects flip = SpriteEffects.None) =>
        b.Draw(sheet, Whole(Spot(x, y)), piece, tint ?? Color.White, 0f, Vector2.Zero, Px, flip, 1f);

    /// <summary>The part of a piece that falls inside of a hole, to the square.</summary>
    private void PutThrough(SpriteBatch b, Rectangle hole, Texture2D sheet, Rectangle piece, float x, float y, Color tint, bool isMirrored = false)
    {
        int left = Math.Max(0, (int)MathF.Floor(hole.X - x)), right = Math.Max(0, (int)MathF.Floor(x + piece.Width - hole.Right)), top = Math.Max(0, (int)MathF.Floor(hole.Y - y)), foot = Math.Max(0, (int)MathF.Floor(y + piece.Height - hole.Bottom));
        int wide = piece.Width - left - right, tall = piece.Height - top - foot;
        if (wide > 0 && tall > 0)
            Put(b, sheet, new Rectangle(piece.X + (isMirrored ? right : left), piece.Y + top, wide, tall), x + left, y + top, tint, isMirrored ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
    }

    /// <summary>
    /// The sky of the hour, clouds, the hills of the season with the farm on them, and what falls from above. Hardly anything
    /// comes out of the hole, and the wall has to be painted over it.
    /// </summary>
    /// <param name="sky">Where the painted sky begins, in squares of the room.</param>
    /// <param name="hills">Where the hills begin: they are nearer, and may move more than the sky.</param>
    /// <param name="foot">The row where the painting ends.</param>
    /// <param name="isMirrored">The other way around, for a second hole that should not show the same hills.</param>
    protected void DrawValley(SpriteBatch b, Rectangle hole, float sky, float hills, float foot, float age, bool isMirrored = false)
    {
        const int house = 105, homeRow = 59, chimney = 116, smokeRow = 46;
        float top = foot - ViewTall, night = Valley.Night;
        bool isDark = night > 0.9f;

        // a square of the painting, wherever it falls
        void Dot(float from, float x, float y, float w, float h, Color color)
        {
            x = isMirrored ? from + ViewWide - x - w : from + x;
            if (x + w > hole.X && x < hole.Right && top + y + h > hole.Y && top + y < hole.Bottom)
                Fill(b, x, top + y, w, h, color);
        }

        PutThrough(b, hole, KitchenArt.View, KitchenArt.SkyOf(Valley.Sky), sky, top, Valley.Sky == 4 && isDark ? new Color(84, 92, 134) : Color.White, isMirrored);
        if (Valley.Sky == 3)
        {
            for (int i = 0; i < 16; i++)
            {
                float shine = MathF.Sin(age * 0.0016f * (1f + i * 0.13f) + i * 2.1f);
                if (shine > 0.2f)
                    Dot(sky, SkyCanvas.Dice(i, 3, 8) * (ViewWide - 4f), SkyCanvas.Dice(i, 4, 8) * 44f, 1f, 1f, DuoInk.Glow(Color.White, shine * 0.9f));
            }
        }
        Color puff = Valley.Sky switch { 0 => new Color(255, 214, 204), 2 => new Color(255, 186, 150), 3 => new Color(84, 96, 150), 4 => isDark ? new Color(96, 104, 142) : new Color(196, 206, 214), _ => Color.White };
        for (int i = 0; i < 5; i++)
        {
            float x = (age * 0.0013f * (1f + i * 0.35f) + i * 47f) % (ViewWide + 30f) - 28f;
            PutThrough(b, hole, ShopArt.Bits, ShopArt.Cloud, sky + x, top + 12f + i * 11f % 27f, puff * (Valley.Sky == 3 ? 0.55f : 0.9f));
        }

        Color ground = isDark ? new Color(70, 80, 142) : Valley.Sky switch { 0 => new Color(238, 214, 226), 2 => new Color(255, 206, 178), 4 => new Color(186, 196, 212), _ => Color.White };
        PutThrough(b, hole, KitchenArt.View, KitchenArt.HillsOf(Valley.Season), hills, top, ground, isMirrored);
        float home = isMirrored ? hills + ViewWide - house - 5f : hills + house + 5f;
        if (night > 0.4f && home > hole.X && home < hole.Right)
        {
            // somebody is at home
            Dot(hills, house, homeRow, 3f, 3f, new Color(255, 226, 140));
            Dot(hills, house + 9f, homeRow, 2f, 3f, new Color(255, 206, 110));
            DuoInk.Soft(b, Spot(home, top + homeRow + 2f), 30f * Px, 22f * Px, HomeLight, 0.3f * night);
        }
        for (int i = 0; i < 5; i++)
        {
            float t = (age / 4200f + i / 5f) % 1f, side = t < 0.35f ? 1f : t < 0.7f ? 2f : 3f;
            Dot(hills, chimney + MathF.Round(MathF.Sin(t * 5f + i) * 1.6f + t * 9f), smokeRow - MathF.Round(t * 22f), side, side, new Color(236, 232, 240) * (0.7f * (1f - t)));
        }

        if (Valley.IsRaining)
        {
            Color drop = new Color(176, 206, 240) * 0.7f;
            for (int i = 0; i < 80; i++)
            {
                float t = (age / 430f + SkyCanvas.Dice(i, 1, 5)) % 1f;
                Fill(b, hole.X - 8f + SkyCanvas.Dice(i, 2, 5) * (hole.Width + 16f) - t * 9f, hole.Y - 4f + t * (hole.Height + 6f), 1f, 3f, drop);
            }
            float flash = Valley.IsStormy ? (age + 900f) % 7400f : 9999f;
            if (flash < 260f)
                Fill(b, hole.X, hole.Y, hole.Width, hole.Height, DuoInk.Glow(Color.White, 0.6f * (1f - flash / 260f)));
        }
        else if (Valley.IsSnowing || Valley.Season is 0 or 2 && !isDark)
        {
            int many = Valley.IsSnowing ? 64 : 12;
            for (int i = 0; i < many; i++)
            {
                float t = (age / (Valley.IsSnowing ? 5400f : 8600f) * (0.8f + 0.5f * SkyCanvas.Dice(i, 3, 6)) + SkyCanvas.Dice(i, 1, 6)) % 1f;
                Fill(b, hole.X + SkyCanvas.Dice(i, 2, 6) * hole.Width + MathF.Sin(t * 14f + i) * 3f, hole.Y - 2f + t * (hole.Height + 3f), 1f, 1f, Valley.IsSnowing ? Color.White : Valley.Season == 0 ? new Color(255, 176, 200) : new Color(232, 128, 48));
            }
        }
        else if (Valley.Season == 1 && isDark)
        {
            for (int i = 0; i < 16; i++)
            {
                float shine = MathF.Sin(age * 0.002f + i * 2.4f);
                if (shine > 0f)
                    Dot(hills, SkyCanvas.Dice(i, 5, 7) * ViewWide + MathF.Sin(age * 0.0006f + i) * 4f, 62f + SkyCanvas.Dice(i, 6, 7) * 22f, 1f, 1f, DuoInk.Glow(new Color(214, 255, 120), shine));
            }
        }
    }
}
