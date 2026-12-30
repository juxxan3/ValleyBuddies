using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// A screen that is a window to the sky: what fills it is painted by the same engine as the flights, and everything that can be
/// touched is made of cloud. One goes in and out of it through a curtain of clouds, unless it is opened from a plane.
/// </summary>
internal abstract class SkyRoom : PaintedRoom
{
    protected const double ShutMs = 380, OpenMs = 620, GlideMs = 560;

    protected static readonly Color Gold = new(255, 216, 104), Edge = new(58, 34, 74);

    protected readonly FlightView View;
    protected readonly CloudMood Clouds;
    private readonly Dictionary<(string, int), CloudText> _fits = new();
    private double _openedAt = -1;
    private bool _isFaulty;

    /// <param name="view">The window of a plane that is already in the air; nothing to open a new one, behind a curtain.</param>
    /// <param name="isClosed">The curtain is already closed, because another room has just been left.</param>
    protected SkyRoom(FlightView? view, CloudMood clouds, bool isClosed)
    {
        (View, HasCurtain, Clouds) = (view ?? new FlightView(), view == null, clouds);
        if (isClosed)
            Age = ShutMs;
        else if (HasCurtain)
            SeasonGame.Say("breathin", 1400, 0.8f);
    }

    /// <summary>The side of a dot of the signs: they grow with the window, but they never hide the sky.</summary>
    protected int Unit => Math.Clamp(Px, 3, PhoneScreen.IsPhone ? 12 : 6);

    /// <summary>v12.1.3 The least that a board leaves free over itself. A phone with the map very near has no height to spare.</summary>
    protected int LeastOver => (PhoneScreen.IsPhone ? 1 : 17) * Unit;

    /// <summary>Whether it has a curtain and a window of its own.</summary>
    protected bool HasCurtain { get; }

    /// <summary>What comes next begins with the curtain closed, so nobody has to open it.</summary>
    protected bool StaysClosed { get; set; }

    protected bool IsOpen => _openedAt >= 0;

    /// <summary>Milliseconds since it can be seen.</summary>
    protected double Since => _openedAt < 0 ? 0 : Age - _openedAt;

    protected override double DarkMs => HasCurtain ? ShutMs : GlideMs;

    // ------------------------------------------------------------------ what each one says of itself
    /// <summary>Behind the curtain: whether everything is ready to be seen.</summary>
    protected abstract bool Prepare();

    /// <summary>A step of the camera and of whatever moves.</summary>
    protected abstract void Step(float dt);

    /// <summary>Fills an image.</summary>
    protected abstract void Film(Scene scene);

    protected abstract void DrawSigns(SpriteBatch b);

    // ------------------------------------------------------------------ its life
    public override void update(GameTime time)
    {
        base.update(time);
        if (!ReferenceEquals(Game1.activeClickableMenu, this))
            return;                                     // it has just been closed
        try
        {
            if (!IsOpen)
            {
                if (IsLeaving || HasCurtain && Age < ShutMs || !Prepare())
                    return;
                Open();
            }
            Step((float)Math.Clamp(time.ElapsedGameTime.TotalMilliseconds, 0, 50) / 1000f);
            if (View.Begin() is { } scene)
            {
                Film(scene);
                View.Paint();
            }
        }
        catch (Exception ex) when (!_isFaulty)
        {
            // a picture that cannot be painted closes the room, and not the game
            _isFaulty = true;
            ModEntry.ModMonitor?.Log($"[Air] The window to the sky closes, because it could not be painted: {ex}", StardewModdingAPI.LogLevel.Warn);
            exitThisMenuNoSound();
        }
    }

    private void Open()
    {
        Step(0f);
        if (HasCurtain)
        {
            Film(View.Begin()!);
            View.PaintNow();
            SeasonGame.Say("breathout", 1400, 0.8f);
        }
        _openedAt = Age;
        Connect();
        if (Game1.options.gamepadControls && Natural != Nothing)
            Jump(Natural);
    }

    /// <summary>Whoever plays without a mouse has the hand there now.</summary>
    protected void Jump(int id)
    {
        if (!IsThere(id))
            return;
        Over = id;
        if (!Game1.options.gamepadControls)
            return;
        Mouse = Hand;
        Game1.setMousePosition(Mouse.X, Mouse.Y, ui_scale: true);
    }

    protected override void GoBack()
    {
        Game1.playSound("bigDeSelect");
        Leave();
    }

    protected override void Finish()
    {
        if (!HasCurtain)
            return;
        View.Dispose();
        if (!StaysClosed)
            FlightHost.Unveil(Clouds);
    }

    public override void draw(SpriteBatch b)
    {
        if (IsOpen)
        {
            View.DrawInMenu(b);
            DrawSigns(b);
            DrawSparks(b);
        }
        if (HasCurtain)
        {
            float closed = IsOpen ? 1f - (float)(Since / OpenMs) : (float)(Age / ShutMs);
            GameBoard.Curtain(b, Clouds, Math.Clamp(Math.Max(closed, Leaving), 0f, 1f), Now);
            if (!IsOpen && Age > ShutMs + 450)
                Waits(b);
        }
        if (IsOpen)
            drawMouse(b, ignore_transparency: true);
    }

    /// <summary>What there is while something is being painted: three hearts that take turns.</summary>
    private static void Waits(SpriteBatch b)
    {
        for (int k = 0; k < 3; k++)
        {
            float hop = MathF.Max(0f, MathF.Sin((float)Now * 0.006f - k * 0.9f)) * 18f;
            CloudBits.Draw(b, CloudBit.Heart, Whole(new Vector2(Game1.uiViewport.Width / 2f + (k - 1) * 52f, Game1.uiViewport.Height / 2f - hop)), Color.White, 4f);
        }
    }

    // ------------------------------------------------------------------ signs
    /// <summary>Words with the size of the signs, broken in rows of that many pixels at most.</summary>
    protected CloudText Fit(string text, int widest)
    {
        if (_fits.TryGetValue((text, widest), out CloudText? known))
            return known;
        if (_fits.Count > 90)
            _fits.Clear();
        return _fits[(text, widest)] = CloudText.InRoom(text, widest, Unit);
    }

    protected override void Arrange()
    {
        _fits.Clear();
        base.Arrange();
    }

    /// <summary>Words over the picture, with a dark line around them so they are read over anything, also over a sea of clouds.</summary>
    internal static void Write(SpriteBatch b, CloudText text, Vector2 at, Color tone, float strength = 1f)
    {
        for (int k = 0; k < 9; k++)
        {
            if (k != 4)
                text.Draw(b, at + new Vector2(k % 3 - 1, k / 3 - 1) * 2f, Edge * (strength * 0.9f));
        }
        text.Draw(b, at + new Vector2(0f, 4f), Edge * (strength * 0.55f));
        text.Draw(b, at, tone * strength);
    }

    /// <summary>The body of a cloud with its soft shadow. The size is the one of what goes inside, in pixels of the screen.</summary>
    protected void Body(SpriteBatch b, Vector2 middle, float wide, float tall, CloudMood mood, float size = 1f, int variant = 1, float strength = 1f)
    {
        CloudSheet sheet = CloudSpeech.SheetFor(new Point(Math.Max(10, (int)(wide / Unit)), Math.Max(8, (int)(tall / Unit))), mood, variant);
        Rectangle source = sheet.Breath((int)(Now / 210) + variant * 3);
        var origin = new Vector2(source.Width / 2f, source.Height / 2f);
        b.Draw(sheet.Texture, Whole(middle + new Vector2(Unit, Unit * 2f)), source, Color.Black * (0.16f * strength), 0f, origin, Unit * size, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, Whole(middle), source, Color.White * strength, 0f, origin, Unit * size, SpriteEffects.None, 1f);
    }

    /// <summary>How large the cloud of a button is, with these words in it.</summary>
    protected Point ButtonSize(CloudText words) => new((int)words.Width + 21 * Unit, Math.Max((int)words.Height + 8 * Unit, 18 * Unit));

    /// <summary>A cloud that can be pressed.</summary>
    /// <param name="open">From 0 to 1 while it comes.</param>
    protected void Button(SpriteBatch b, int id, CloudText words, float open, bool can = true, CloudMood usual = CloudMood.Day)
    {
        if (open <= 0f)
            return;
        Rectangle box = BoxOf(id);
        float swell = SwellOf(id);
        bool isOver = Over == id && can;
        CloudMood mood = isOver ? CloudMood.Sunny : can ? usual : CloudMood.Rain;
        var at = new Vector2(box.Center.X + ShakeOf(id), box.Center.Y - swell * Unit * 1.4f - (isOver ? MathF.Abs(MathF.Sin((float)Now * 0.005f)) * Unit : 0f));
        Body(b, at, words.Width + 7 * Unit, Math.Max(words.Height + Unit, 10 * Unit), mood, GameBoard.Spring(open), id % 3);
        if (open > 0.6f)
            words.Draw(b, Whole(at - new Vector2(0f, Unit * 0.5f)), CloudMoods.Ink(mood).Text * (can ? 1f : 0.62f));
    }

    /// <summary>A name in large letters, by its middle.</summary>
    /// <returns>The room that it takes when all its letters are there.</returns>
    protected Rectangle Large(SpriteBatch b, string text, Vector2 middle, float wanted, int widest, int tallest, Color tone, float strength = 1f, int shown = 999)
    {
        float size = DuoInk.Fitting(text, wanted * Unit / 4f, widest, tallest);
        int wide = DuoInk.Letters(null, text, 0, 0, size, tone, Edge), high = DuoInk.LettersHeight(text, size);
        var box = new Rectangle((int)(middle.X - wide / 2f), (int)(middle.Y - high / 2f), wide, high);
        DuoInk.Letters(b, text, box.X, box.Y, size, tone * strength, Edge * strength, shown);
        return box;
    }
}
