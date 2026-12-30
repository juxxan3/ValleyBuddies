using System;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// The words of somebody inside one of our own menus: the same living cloud as over the heads of the world, placed by hand.
/// It is born, it is written letter by letter with the voice of who speaks, it breathes, and it breaks up when it is over.
/// </summary>
internal sealed class CloudNote
{
    private const int Pixel = CloudSheet.Pixel;
    private const double BirthMs = 48, BreathMs = 190, WordsWaitMs = 190, FarewellMs = 420;

    private readonly CloudText _words;
    private readonly CloudMood _mood;
    private readonly int _letters, _seed, _wide, _tall;
    private readonly float _times;
    private readonly double _lasts;
    private double _born = -1, _left = -1;
    private int _spoken = -1;

    /// <summary>Words and air: what the cloud covers, without its loose puffs.</summary>
    internal int Width { get; }
    internal int Height { get; }

    /// <summary>Whose voice is heard while it is written, or nobody's.</summary>
    internal CloudVoice.Voice? Voice { get; init; }

    /// <summary>For a menu that only shows what is inside a frame: how its pictures are cut, since a large cloud has to start its own.</summary>
    internal RasterizerState? Frame { get; init; }

    /// <summary>Whether there are words still to come.</summary>
    internal bool IsBeingSaid => _born >= 0 && _left < 0 && _spoken < _letters;

    /// <param name="who">Whose voice is heard while it is written; nobody's if null.</param>
    /// <param name="lasts">Milliseconds until it leaves by itself; zero to stay.</param>
    /// <param name="px">The side of a square of the room it is in: in a large window cloud and letters grow with it.</param>
    internal CloudNote(NPC? who, string text, CloudMood mood, int widest, double lasts = 0, int px = Pixel)
    {
        Voice = who == null ? null : CloudVoice.Voice.Of(who);
        _mood = mood;
        _lasts = lasts;
        px = Math.Max(Pixel, px);
        _times = px / (float)Pixel;
        _words = CloudText.InRoom(text, widest, px);
        foreach (string row in _words.Rows)
            _letters += row.Length;
        _seed = text.Length;
        _wide = Math.Max(48, ((int)(_words.Width / _times) + 27) / Pixel * Pixel);
        _tall = Math.Max(32, ((int)(_words.Height / _times) + 23) / Pixel * Pixel);
        Width = (int)(_wide * _times);
        Height = (int)(_tall * _times);
    }

    /// <summary>Everything but the letters is painted at its usual size and enlarged at once.</summary>
    private void Enlarge(SpriteBatch b, bool isLarger)
    {
        if (_times <= 1f)
            return;
        b.End();
        if (isLarger)
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, Frame, null, Matrix.CreateScale(_times, _times, 1f));
        else
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, Frame);
    }

    /// <summary>How long it takes to read, more or less.</summary>
    internal static double TimeFor(string text) => 1900 + text.Length * 46;

    internal bool IsGone(double now) => _left >= 0 && now - _left >= FarewellMs;

    internal bool IsLeaving => _left >= 0;

    /// <summary>Says at once whatever was still to be said.</summary>
    internal void Hurry(double now)
    {
        if (_born >= 0)
            _born = Math.Min(_born, now - WordsWaitMs - 1600);
    }

    internal void Leave(double now)
    {
        if (_left < 0)
            _left = now;
    }

    /// <summary>Draws it by its middle; three little puffs go from it towards <paramref name="mouth"/>.</summary>
    internal void Draw(SpriteBatch b, Vector2 middle, Vector2? mouth, double now, float strength = 1f)
    {
        if (_born < 0)
            _born = now;
        if (_lasts > 0 && now - _born > _lasts)
            Leave(now);
        if (IsGone(now) || strength <= 0.01f)
            return;

        double age = now - _born;
        float gone = _left < 0 ? 0f : (float)Math.Clamp((now - _left) / FarewellMs, 0, 1);
        CloudSheet sheet = CloudSpeech.SheetFor(new Point(_wide / Pixel, _tall / Pixel), _mood, _seed % 3);
        int birth = (int)(age / BirthMs);
        Rectangle source = _left >= 0
            ? sheet.Farewell((int)(gone * CloudSheet.FarewellFrames))
            : birth < CloudSheet.BirthFrames ? sheet.Birth(birth) : sheet.Breath((int)(age / BreathMs));
        float seen = strength * (1f - gone * gone * 0.85f), grown = (float)Math.Clamp(age / (BirthMs * CloudSheet.BirthFrames), 0, 1) * (1f - gone);

        middle = new Vector2(MathF.Round(middle.X), MathF.Round(middle.Y + MathF.Sin((float)now * 0.0016f + _seed) * 2f * _times));
        Vector2 center = middle / _times;
        var corner = new Vector2(center.X - sheet.FrameWidth * Pixel / 2, center.Y - sheet.FrameHeight * Pixel / 2);
        var inner = new Rectangle((int)center.X - _wide / 2, (int)center.Y - _tall / 2, _wide, _tall);

        Enlarge(b, true);
        CloudWeather.Behind(b, _mood, inner, grown, seen, now);
        b.Draw(sheet.Texture, corner + new Vector2(4f, 8f), source, Color.Black * (0.16f * seen), 0f, Vector2.Zero, Pixel, SpriteEffects.None, 1f);
        if (mouth is { } to)
            DrawTail(b, sheet, inner, to / _times, age, gone, Color.White * seen, now);
        b.Draw(sheet.Texture, corner, source, Color.White * seen, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 1f);
        Enlarge(b, false);

        if (age >= WordsWaitMs)
        {
            int shown = _letters;
            if (TogetherOptions.Current.LettersOneByOne)
                shown = Math.Min(_letters, (int)((age - WordsWaitMs) / Math.Min(30.0, 1500.0 / Math.Max(1, _letters))));
            if (shown != _spoken)
            {
                if (shown < _letters && Voice is { } voice)
                    CloudVoice.SpeakInMenu(voice, shown);
                _spoken = shown;
            }
            _words.Draw(b, middle, CloudMoods.Ink(_mood).Text * (strength * Math.Max(0f, 1f - gone * 2.2f)), shown);
        }
        Enlarge(b, true);
        CloudWeather.InFront(b, _mood, inner, grown, seen, now, _seed);
        Enlarge(b, false);
    }

    private static void DrawTail(SpriteBatch b, CloudSheet sheet, Rectangle inner, Vector2 mouth, double age, float gone, Color paper, double now)
    {
        // from the nearest side of the cloud, bending towards the mouth
        var from = new Vector2(Math.Clamp(mouth.X, inner.Left - 26f, inner.Right + 26f), Math.Clamp(mouth.Y, inner.Top + 8f, inner.Bottom + 26f));
        if (from.X > inner.Left && from.X < inner.Right && from.Y < inner.Bottom)
            return;
        for (int i = 0; i < CloudSheet.TailPuffs; i++)
        {
            if (age < (CloudSheet.TailPuffs - 1 - i) * 55 || gone > 0.25f + i * 0.2f)
                continue;
            float along = i * 0.46f;
            var at = new Vector2(MathHelper.Lerp(from.X, mouth.X, along), MathHelper.Lerp(from.Y, mouth.Y, along * along));
            at.X += MathF.Sin((float)now * 0.0034f + i * 1.9f) * (3f - i);
            at.Y += MathF.Cos((float)now * 0.0029f + i * 1.4f) * 2f - gone * 18f;
            Rectangle source = sheet.Tail(i);
            b.Draw(sheet.Texture, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), source, paper * (1f - gone), 0f, new Vector2(source.Width / 2f, source.Height / 2f), Pixel, SpriteEffects.None, 1f);
        }
    }
}
