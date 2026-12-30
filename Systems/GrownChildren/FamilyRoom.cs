using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>A painted place where something of the family is lived: pages to read, words in clouds, and something to do with the hand.</summary>
internal abstract class FamilyRoom : PaintedRoom
{
    protected const int Page = 60;
    private const double LettersPerSecond = 36;
    private static readonly Rectangle Label = new(0, 0, 60, 13);

    private double _beatAt;
    private string _text = string.Empty;
    private Said? _note, _old;
    private bool _isDone;

    /// <param name="Mouth">Over whose head it is, in squares.</param>
    /// <param name="Aside">How far to one side, so that it covers nothing that matters.</param>
    private sealed record Said(CloudNote Note, Vector2 Mouth, float Aside);

    protected override double DarkMs => 420;

    /// <summary>How long the present part has lasted.</summary>
    protected double Since => Age - _beatAt;

    /// <summary>How many letters of the page have been read.</summary>
    private int Letters => (int)Math.Max(0, (Since - 260) * LettersPerSecond / 1000);

    protected bool IsRead => Letters >= _text.Length;

    protected bool IsSilent => _note == null;

    /// <summary>Whether somebody still has words to say.</summary>
    protected bool IsTalking => _note is { Note.IsBeingSaid: true };

    protected void HurryWords() => _note?.Note.Hurry(Now);

    protected bool IsDone => _isDone;

    protected static Texture2D Bits => WardrobeModule.Art("assets/evening/growth_bits.png");

    protected override int Behind(int x, int y) => Page;

    protected override int Natural => Page;

    protected override void Point(int over)
    {
        if (over == Page)
            Over = Page;
        else
            base.Point(over);
    }

    protected override void GoBack()
    {
        Game1.playSound("bigDeSelect");
        LeaveOnce();
    }

    /// <summary>True only the first time.</summary>
    protected bool EndOnce() => !_isDone && (_isDone = true);

    /// <summary>The window that opens as soon as this one is closed, with nothing in between.</summary>
    protected Func<StardewValley.Menus.IClickableMenu?>? Next { get; set; }

    protected void LeaveOnce()
    {
        if (!EndOnce())
            return;
        if (Next is not { } next)
        {
            Leave();
            return;
        }
        Leave(() =>
        {
            exitThisMenuNoSound();
            if (next() is { } window)
                Game1.activeClickableMenu = window;
        });
    }

    // ------------------------------------------------------------------ pages and words
    /// <param name="keepsWords">Whether the last cloud stays: it is the question that is being answered.</param>
    protected void Turn(bool keepsWords = false)
    {
        (_beatAt, _text) = (Age, string.Empty);
        if (!keepsWords)
            Hush();
        Connect();
    }

    /// <summary>Where the words of the room are kept.</summary>
    protected virtual string KeyOf(string key) => "grown_child.scene." + key;

    protected void Read(string key, object tokens)
    {
        Turn();
        _text = I18n.Get(KeyOf(key), tokens);
        Game1.playSound(TradesBook.PageCue);
    }

    /// <summary>A click finishes the page, and the next one turns it.</summary>
    /// <returns>Whether there was something left to read.</returns>
    protected bool Hurry()
    {
        if (IsRead)
            return false;
        _beatAt = Math.Min(_beatAt, Age - 260 - _text.Length * 1000 / LettersPerSecond);
        return true;
    }

    protected void Speak(NPC? who, string key, CloudMood mood, Vector2 mouth, float aside, object tokens)
    {
        Hush();
        _note = new Said(new CloudNote(who, I18n.Get(KeyOf(key), tokens), mood, 116 * Px, 0, Px), mouth, aside);
    }

    protected void MoveWords(Vector2 mouth)
    {
        if (_note != null)
            _note = _note with { Mouth = mouth };
    }

    protected void Hush()
    {
        if (_note == null)
            return;
        _note.Note.Leave(Now);
        (_old, _note) = (_note, null);
    }

    protected static string DateOf(int day)
    {
        day = Math.Max(0, day);
        return I18n.Get("grown_child.scene.date", new { day = day % 28 + 1, season = I18n.Get("grown_child.scene.season." + day / 28 % 4) });
    }

    // ------------------------------------------------------------------ how it is drawn
    /// <summary>The page, once there is something to read.</summary>
    /// <param name="hasMore">Whether it can be turned.</param>
    protected void DrawPage(SpriteBatch b, bool hasMore)
    {
        if (_text.Length == 0)
            return;
        float open = Ease(Math.Clamp((float)Since / 200f, 0f, 1f));
        Rectangle card = Box(36, 139, 248, 37);
        PaperSign.DrawCard(b, Px, card);
        Words(_text, 218).Draw(b, new Vector2(card.Center.X, card.Center.Y - Px * 0.5f), PaperSign.Ink * open, Letters);
        if (!IsRead || !hasMore)
            return;
        // the corner of the page moves: there is more
        float nod = MathF.Round(MathF.Abs(MathF.Sin((float)Age * 0.004f)) * 2f);
        for (int i = 0; i < 4; i++)
            Fill(b, 273f + i + nod, 166f + i, 1f, 7f - 2f * i, PaperSign.Pale);
    }

    protected void DrawNotes(SpriteBatch b)
    {
        void Put(Said? said, bool isOld)
        {
            if (said == null || isOld && said.Note.IsGone(Now))
                return;
            float half = said.Note.Height / (2f * Px), wide = said.Note.Width / (2f * Px);
            Vector2 middle = new(Math.Clamp(said.Mouth.X + said.Aside, wide + 4f, 316f - wide), Math.Max(half + 5f, said.Mouth.Y - 8f - half));
            said.Note.Draw(b, Spot(middle.X, middle.Y), isOld ? null : Spot(said.Mouth.X, said.Mouth.Y), Now);
        }
        Put(_old, isOld: true);
        Put(_note, isOld: false);
    }

    /// <summary>A paper label with a date, whose tip points to the right.</summary>
    /// <param name="open">From nothing to its whole size.</param>
    /// <param name="glow">How much it calls for attention.</param>
    protected void DrawDate(SpriteBatch b, Vector2 tip, string words, float open, float glow, float strength = 1f)
    {
        if (open <= 0f)
            return;
        if (glow > 0f)
            DuoInk.Soft(b, tip - new Vector2(30f * Px, 0f), 92f * Px, 40f * Px, new Color(255, 236, 160), 0.7f * glow);
        b.Draw(Bits, tip, Label, Color.White * strength, 0f, new Vector2(60f, 6.5f), Px * open, SpriteEffects.None, 1f);
        if (open > 0.8f)
            Words(words, 53).Draw(b, tip - new Vector2(33f * Px, 0f), PaperSign.Ink);
    }

    /// <summary>Something that comes up and goes a little too far before it settles.</summary>
    protected static float Pop(double t)
    {
        float back = (float)Math.Clamp(t, 0, 1) - 1f;
        return 1f + 2.7f * back * back * back + 1.7f * back * back;
    }
}
