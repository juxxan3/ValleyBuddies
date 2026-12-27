using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Keepsakes;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The camera of a flight. Whoever goes along counts to three, or the farmer presses a button, and out comes a white card on which
/// the photo appears little by little, as it did with the cameras of before. Nothing flashes.
/// </summary>
internal sealed class Shutter : IDisposable
{
    private const double CountMs = 2700, ComesMs = 420, DevelopsMs = 1700, StaysMs = 5200, LeavesMs = 460;

    /// <summary>The white around a photo, in its own dots: thin at three sides and wide at the foot.</summary>
    private const int Rim = 6, Foot = 17;

    private static readonly Color Paper = new(255, 250, 236), Shade = new(214, 200, 186), Line = new(92, 66, 78), Blank = new(236, 226, 204);

    private Texture2D? _card;
    private CloudText? _place;
    private double _since, _left = -1;

    /// <summary>A photo has been asked for, and it is taken as soon as nobody is painting.</summary>
    public bool IsDue { get; private set; }

    /// <summary>The colors have just finished coming out: a good moment to say something about it.</summary>
    public bool IsDeveloped { get; private set; }

    /// <summary>The photos of this flight, by their place in the album. Their frames wait on the ground.</summary>
    public readonly List<int> Album = new();

    /// <summary>Whether it is in the middle of something.</summary>
    private bool IsBusy => IsDue || _left >= 0 || _card != null && _since < DevelopsMs;

    /// <param name="counts">Somebody counts to three before it.</param>
    public bool Ask(bool counts)
    {
        if (IsBusy)
            return false;
        if (counts)
            _left = CountMs;
        else
            IsDue = true;
        return true;
    }

    public void Step(double ms)
    {
        double before = _since;
        _since += ms;
        IsDeveloped = _card != null && before < DevelopsMs && _since >= DevelopsMs;
        if (_card != null && _since >= StaysMs + LeavesMs)
        {
            _card.Dispose();
            _card = null;
        }
        if (_left < 0)
            return;
        int number = Number;
        _left -= ms;
        if (_left <= 0)
            (_left, IsDue) = (-1, true);
        else if (Number != number)
            SeasonGame.Say("smallSelect", 1200, 0.6f);
    }

    private int Number => (int)Math.Ceiling(_left / (CountMs / 3));

    /// <summary>Takes it, keeps it in the album and brings out its card.</summary>
    /// <returns>Whether there was room for it in the album.</returns>
    public bool Take(Trip trip)
    {
        IsDue = false;
        string place = (trip.Under ?? trip.Sky.Nearest(trip.Plane.At.X, trip.Plane.At.Y, out _))?.Plot.Name ?? trip.From.Place;
        Color[] photo = trip.Photograph(PhotoStudio.WideWidth, PhotoStudio.WideHeight, 1.6f, out Point middle);
        int slot = PhotoStudio.Save(trip.Me, trip.Mate == null ? Array.Empty<NPC>() : new[] { trip.Mate }, photo, middle, 56, place);
        if (slot == 0)
            return false;
        Album.Add(slot);
        SeasonGame.Say("cameraNoise", 1200, 0.9f);
        _card?.Dispose();
        _card = Print(photo);
        _place = CloudText.Fit(Game1.smallFont, Cockpit.NameOf(place), 420);
        _since = 0;
        return true;
    }

    /// <summary>The card with its photo, without the light that still covers it.</summary>
    private static Texture2D Print(Color[] photo)
    {
        const int wide = PhotoStudio.WideWidth + Rim * 2, tall = PhotoStudio.WideHeight + Rim + Foot;
        var card = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                int edge = Math.Min(Math.Min(x, wide - 1 - x), Math.Min(y, tall - 1 - y)), px = x - Rim, py = y - Rim;
                bool corner = (x < 2 || x > wide - 3) && (y < 2 || y > tall - 3) && (x is 0 || x == wide - 1 || y is 0 || y == tall - 1);
                bool isPhoto = px >= 0 && py >= 0 && px < PhotoStudio.WideWidth && py < PhotoStudio.WideHeight;
                card[y * wide + x] = corner ? Color.Transparent
                    : isPhoto ? photo[py * PhotoStudio.WideWidth + px]
                    : edge == 0 ? Line
                    : px == -1 || py == -1 || px == PhotoStudio.WideWidth || py == PhotoStudio.WideHeight ? Shade
                    : y == tall - 2 || x == wide - 2 ? Shade
                    : Paper;
            }
        }
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        texture.SetData(card);
        return texture;
    }

    // ------------------------------------------------------------------ on the screen
    /// <param name="keeper">Where the face of whoever goes along is: the card ends there.</param>
    public void Draw(SpriteBatch b, Vector2 keeper, double now)
    {
        int px = Game1.uiViewport.Height >= 1000 ? 3 : 2;
        var home = new Vector2(48f + (PhotoStudio.WideWidth / 2f + Rim) * px, Game1.uiViewport.Height * 0.42f);
        if (_left >= 0)
        {
            string number = Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            double past = 1 - (_left / (CountMs / 3) - Math.Floor(_left / (CountMs / 3)));
            float larger = 3.4f + GameBoard.Spring((float)Math.Min(1, past * 3)) * 0.8f;
            int wide = DuoInk.Letters(null, number, 0, 0, larger, Color.White, Line), tall = DuoInk.LettersHeight(number, larger);
            DuoInk.Letters(b, number, (int)(home.X - wide / 2f), (int)(home.Y - tall / 2f), larger, new Color(255, 216, 104), new Color(58, 34, 74));
        }
        if (_card is not { IsDisposed: false } card)
            return;

        // it comes out of the side, swings until it is still and, at the end, whoever goes along keeps it
        float comes = GameBoard.Spring((float)(_since / ComesMs)), goes = GameBoard.Ease((float)((_since - StaysMs) / LeavesMs)), age = (float)_since / 1000f;
        Vector2 at = new Vector2(MathHelper.Lerp(-card.Width * px, home.X, comes), home.Y + MathF.Sin((float)now * 0.0019f) * 4f);
        at = GameBoard.Snap(Vector2.Lerp(at, keeper, goes * goes));
        float turn = -0.045f + MathF.Sin(age * 7f) * 0.09f * MathF.Exp(-age * 2.4f) + goes * 0.7f, size = px * (1f - goes * 0.9f);
        var middle = new Vector2(card.Width / 2f, card.Height / 2f);
        b.Draw(card, at + new Vector2(6f, 10f), null, Color.Black * 0.22f, turn, middle, size, SpriteEffects.None, 1f);
        b.Draw(card, at, null, Color.White, turn, middle, size, SpriteEffects.None, 1f);
        float white = 1f - GameBoard.Ease((float)((_since - ComesMs * 0.6) / (DevelopsMs - ComesMs * 0.6)));
        if (white > 0f)
        {
            // the photo is still on its way: the paper, that becomes clear
            (float s, float c) = MathF.SinCos(turn);
            Vector2 off = new Vector2(0f, (Rim - Foot) / 2f) * size;
            b.Draw(Game1.staminaRect, at + new Vector2(off.X * c - off.Y * s, off.X * s + off.Y * c), new Rectangle(0, 0, 1, 1), Blank * white, turn, new Vector2(0.5f, 0.5f), new Vector2(PhotoStudio.WideWidth, PhotoStudio.WideHeight) * size, SpriteEffects.None, 1f);
        }
        if (_place != null && white < 1f)
            SkyRoom.Write(b, _place, GameBoard.Snap(new Vector2(at.X, at.Y + (card.Height / 2f + 12f) * px)), Color.White, (1f - white) * (1f - goes));
    }

    public void Dispose()
    {
        _card?.Dispose();
        _card = null;
    }
}
