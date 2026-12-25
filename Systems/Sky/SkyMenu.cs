using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// The sky of the two of them: the player and a companion on a hill, from behind, looking at the constellation that their
/// own memories draw. Every star can be touched: it sounds with its note and opens the photo of that moment. The other
/// companions have their own piece of the sky at both sides, as in a planetarium.
/// </summary>
internal sealed class SkyMenu : IClickableMenu, IDisposable
{
    private const double DarkMs = 260, ClearMs = 620, TiltMs = 1700, FirstStarMs = 760, NextSkyMs = 240, StarMs = 150, LineMs = 260, PaintMs = 1100, CloseMs = 200, LeaveMs = 340;
    private const float Tilt = 46f;                                 // how far down the look starts, in squares of the art

    private const int Nothing = -1, Close = 100, Before = 101, After = 102, Lamp = 103, Scope = 104, Friend = 105, Tree = 106, Village = 107, Comet = 108;

    private static readonly Color Deep = new(8, 9, 30);

    /// <summary>One piece of the sky: a companion and the stars they share with the player.</summary>
    private sealed class Piece
    {
        public string Who = string.Empty, Name = string.Empty;
        public NPC? Npc;
        public SkyPage Page = null!;
        public SkyFigure Figure = null!;
        public Texture2D? Painting, Body;
        public Rectangle Back, Face;
        public double Since = -1;                                   // when it was looked at for the first time
        public int Chimed;
        public bool Couple;
        public readonly Dictionary<int, Texture2D?> Photos = new();
    }

    private struct Spark
    {
        public Vector2 At, Way;
        public double Born;
        public CloudBit Bit;
    }

    private readonly List<Piece> _pieces = new();
    private readonly Dictionary<(string, int), CloudText> _texts = new();
    private readonly HashSet<int> _dark = new();                    // windows of the village that were put out
    private readonly List<Spark> _sparks = new();
    private readonly BlendState?[] _light = new BlendState?[9];

    private SkyScene _scene = null!;
    private Texture2D _ramp = null!;
    private int _px = 4, _at;
    private float _unit = 4.8f, _view, _lamp = 1f, _shake, _card, _big, _hop;
    private bool _lampOn = true, _wantsBig, _disposed;
    private double _age, _closing = -1, _song = -1, _cometAt = 4200, _cometFrom = -1;
    private int _over = Nothing, _cardStar = Nothing, _sung;
    private Vector2 _cometStart, _cometWay;
    private Point _mouse = new(-1, -1);
    private Rectangle _cardBox;
    private int _plateTop;                                          // where the cloud with the words starts

    private static double _leftAt = -10000;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    // ------------------------------------------------------------------ opening
    /// <summary>Opens the sky of a companion.</summary>
    internal static void Open(string who)
    {
        if (!Context.IsWorldReady || Game1.eventUp)
            return;
        StarBirth.Dismiss();
        Game1.activeClickableMenu = new SkyMenu(who);
    }

    private SkyMenu(string who) : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height)
    {
        List<string> known = SkyMemory.Known(Game1.player);
        if (!known.Contains(who))
            known.Add(who);
        foreach (string name in known)
            _pieces.Add(PieceOf(name));
        _at = known.IndexOf(who);
        _view = _at;
        _pieces[_at].Since = FirstStarMs;
        Arrange();
        SkyTune.StartMusic();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    private static Piece PieceOf(string name)
    {
        NPC? npc = Game1.getCharacterFromName(name, mustBeVillager: false);
        var piece = new Piece { Who = name, Npc = npc, Name = npc?.displayName ?? NPC.GetDisplayName(name), Page = SkyMemory.Of(Game1.player, name), Figure = SkyFigure.Of(name) };
        piece.Couple = npc != null && CloudWheel.IsRomantic(npc);
        try
        {
            piece.Body = npc?.Sprite?.Texture ?? Game1.content.Load<Texture2D>("Characters\\" + NPC.getTextureNameForCharacter(name));
            int w = npc?.Sprite?.SpriteWidth ?? 16, h = npc?.Sprite?.SpriteHeight ?? 32;
            piece.Back = new Rectangle(0, piece.Body.Height >= h * 3 ? h * 2 : 0, w, h);
            Rectangle face = npc?.getMugShotSourceRect() ?? new Rectangle(0, 0, 16, 24);
            piece.Face = new Rectangle(face.X, face.Y, face.Width, Math.Min(16, face.Height));
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Sky] {name} has no picture for the hill: {ex.Message}", LogLevel.Trace);
        }
        return piece;
    }

    private Piece Here => _pieces[_at];

    // ------------------------------------------------------------------ where everything goes
    private void Arrange()
    {
        int w = Game1.uiViewport.Width, h = Game1.uiViewport.Height;
        (xPositionOnScreen, yPositionOnScreen, width, height) = (0, 0, w, h);
        _px = Math.Max(2, (int)MathF.Round(Math.Min(w / 320f, h / 180f)));
        _scene?.Dispose();
        _scene = new SkyScene((w + _px - 1) / _px, (h + _px - 1) / _px, Game1.season);
        _unit = Math.Min(_scene.Height * 0.6f / SkyFigure.Tall, _scene.Width * 0.52f / SkyFigure.Wide);
        foreach (Piece piece in _pieces)
        {
            piece.Painting?.Dispose();
            piece.Painting = null;
        }
        _texts.Clear();

        if (_ramp == null || _ramp.IsDisposed)
        {
            // what the curtains of the northern lights are made of: strong below, gone above
            var ramp = new Color[12];
            for (int i = 0; i < ramp.Length; i++)
                ramp[i] = Color.White * MathF.Pow((i + 1) / 12f, 1.5f);
            _ramp = new Texture2D(Game1.graphics.GraphicsDevice, 1, ramp.Length);
            _ramp.SetData(ramp);
        }
        Connect();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Arrange();

    /// <summary>How much larger than usual the words and the buttons are: in a large window they grow with the sky.</summary>
    private float Grown => Math.Max(1f, _px / 4f);

    private Rectangle CloseBox => ButtonAt(width - (int)(42 * Grown), (int)(42 * Grown), 52);
    private Rectangle BeforeBox => ButtonAt((int)(70 * Grown), (int)(height * 0.36f), 88);
    private Rectangle AfterBox => ButtonAt(width - (int)(70 * Grown), (int)(height * 0.36f), 88);

    private Rectangle ButtonAt(int x, int y, int side) => new(x - (int)(side * Grown) / 2, y - (int)(side * Grown) / 2, (int)(side * Grown), (int)(side * Grown));
    private Rectangle Squares(int x, int y, int w, int h) => new(x * _px, y * _px, w * _px, h * _px);
    private Rectangle LampBox => Squares(_scene.Lantern.X - 5, _scene.Lantern.Y - 13, 11, 16);
    private Rectangle ScopeBox => Squares(_scene.Telescope.X - 9, _scene.Telescope.Y - 19, 19, 21);
    private Rectangle FriendBox => Squares(_scene.Middle - 19, (int)_scene.GroundAt(_scene.Middle) - 25, 17, 30);
    private Rectangle TreeBox => Squares(_scene.Leaves.X + 14, 0, _scene.Leaves.Width - 14, _scene.Leaves.Height - 12);

    /// <summary>Where a star of the figure is, in squares of the scene.</summary>
    private Vector2 Spot(Piece piece, int star, float shift)
    {
        Vector2 at = piece.Figure.Stars[star];
        return new Vector2(MathF.Round(_scene.Middle + shift + (at.X - SkyFigure.Wide / 2f) * _unit), MathF.Round(_scene.Height * 0.355f + (at.Y - SkyFigure.Tall / 2f) * _unit));
    }

    private void Connect()
    {
        const int near = ClickableComponent.SNAP_AUTOMATIC;
        allClickableComponents = new List<ClickableComponent>();
        void Add(int id, Rectangle box, string name) => allClickableComponents.Add(new ClickableComponent(box, name) { myID = id, leftNeighborID = near, rightNeighborID = near, upNeighborID = near, downNeighborID = near });
        for (int i = 0; i < SkyFigure.Full; i++)
        {
            Vector2 at = Spot(Here, i, 0f) * _px;
            Add(i, new Rectangle((int)at.X - 20, (int)at.Y - 20, 40, 40), "star");
        }
        Add(Close, CloseBox, "close");
        Add(Lamp, LampBox, "lamp");
        Add(Scope, ScopeBox, "scope");
        Add(Friend, FriendBox, "friend");
        if (_pieces.Count > 1)
        {
            Add(Before, BeforeBox, "before");
            Add(After, AfterBox, "after");
        }
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(0);
        snapCursorToCurrentSnappedComponent();
    }

    // ------------------------------------------------------------------ the life of the sky
    public override void update(GameTime time)
    {
        base.update(time);
        double past = time.ElapsedGameTime.TotalMilliseconds;
        _age += past;
        float quick = 1f - MathF.Exp(-(float)past * 0.012f), slow = 1f - MathF.Exp(-(float)past * 0.0052f);
        _view += (_at - _view) * slow;
        if (MathF.Abs(_at - _view) < 0.002f)
            _view = _at;
        _lamp += ((_lampOn ? 1f : 0f) - _lamp) * quick;
        _shake *= MathF.Exp(-(float)past * 0.0016f);
        _hop *= MathF.Exp(-(float)past * 0.01f);
        _card += ((_over is >= 0 and < SkyFigure.Full && _over < Here.Page.Stars.Count ? 1f : 0f) - _card) * quick;
        _big += ((_wantsBig ? 1f : 0f) - _big) * quick;

        if (_closing >= 0 && _age - _closing > CloseMs)
        {
            _leftAt = Now;
            exitThisMenuNoSound();
            return;
        }
        Chime();
        if (_cometFrom < 0 && _age > _cometAt)
            Launch();
        else if (_cometFrom >= 0 && _age - _cometFrom > 1100)
            _cometFrom = -1;
        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            if (_age - _sparks[i].Born > 900)
                _sparks.RemoveAt(i);
        }
    }

    /// <summary>The stars sound as they light up, one after the other, and again when somebody asks for the song.</summary>
    private void Chime()
    {
        Piece piece = Here;
        int count = Math.Min(piece.Page.Stars.Count, SkyFigure.Full);
        if (piece.Since >= 0 && piece.Chimed < count && _age >= piece.Since + piece.Chimed * StarMs)
        {
            SkyTune.Play(piece.Figure, piece.Chimed, 0.34f);
            piece.Chimed++;
        }
        if (_song < 0)
            return;
        while (_sung < count && _age - _song >= SkyTune.StartOf(_sung))
        {
            SkyTune.Play(piece.Figure, _sung, 0.95f);
            _sung++;
        }
        if (_age - _song > SkyTune.StartOf(count) + 900)
            _song = -1;
    }

    private void Launch()
    {
        _cometFrom = _age;
        _cometAt = _age + 5200 + Game1.random.Next(8200);
        bool left = Game1.random.Next(2) == 0;
        _cometStart = new Vector2(_scene.Width * (left ? 0.08f + 0.3f * (float)Game1.random.NextDouble() : 0.6f + 0.3f * (float)Game1.random.NextDouble()), _scene.Horizon * (0.05f + 0.3f * (float)Game1.random.NextDouble()));
        _cometWay = new Vector2(left ? 1f : -1f, 0.42f + 0.25f * (float)Game1.random.NextDouble()) * (_scene.Width * 0.3f);
    }

    private Vector2 CometNow(double age)
    {
        float t = (float)Math.Clamp(age / 1000, 0, 1);
        return _cometStart + _cometWay * t;
    }

    private void Burst(Vector2 at, CloudBit bit, int count, float strength)
    {
        for (int i = 0; i < count; i++)
        {
            float way = i * MathF.Tau / count + 0.3f;
            _sparks.Add(new Spark { At = at, Way = new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f) * strength * (i % 2 == 0 ? 1f : 0.62f), Born = _age, Bit = bit });
        }
    }

    // ------------------------------------------------------------------ touching
    private int At(int x, int y)
    {
        if (CloseBox.Contains(x, y))
            return Close;
        if (_pieces.Count > 1)
        {
            if (BeforeBox.Contains(x, y))
                return Before;
            if (AfterBox.Contains(x, y))
                return After;
        }
        if (_cometFrom >= 0 && Vector2.Distance(CometNow(_age - _cometFrom) * _px, new Vector2(x, y)) < 46f)
            return Comet;

        int best = Nothing;
        float closest = Math.Max(26f, 7f * _px);
        if (MathF.Abs(_view - _at) < 0.05f && _age > FirstStarMs)
        {
            for (int i = 0; i < SkyFigure.Full; i++)
            {
                float far = Vector2.Distance((Spot(Here, i, 0f) + new Vector2(0.5f)) * _px, new Vector2(x, y));
                if (far < closest)
                    (closest, best) = (far, i);
            }
        }
        if (best != Nothing)
            return best;
        if (LampBox.Contains(x, y))
            return Lamp;
        if (ScopeBox.Contains(x, y))
            return Scope;
        if (FriendBox.Contains(x, y))
            return Friend;
        if (WindowAt(x, y) >= 0)
            return Village;
        return TreeBox.Contains(x, y) ? Tree : Nothing;
    }

    private int WindowAt(int x, int y)
    {
        int best = -1;
        float closest = 5f * _px;
        for (int i = 0; i < _scene.Windows.Count; i++)
        {
            float far = Vector2.Distance(new Vector2(_scene.Windows[i].X + 1, _scene.Windows[i].Y + 1) * _px, new Vector2(x, y));
            if (far < closest)
                (closest, best) = (far, i);
        }
        return best;
    }

    private void Point(int over)
    {
        if (over == _over)
            return;
        _over = over;
        if (over is < 0 or >= SkyFigure.Full)
            return;
        if (over < Here.Page.Stars.Count)
        {
            _cardStar = over;
            _card = Math.Min(_card, 0.35f);
            SkyTune.Play(Here.Figure, over, 0.8f);
        }
    }

    public override void performHoverAction(int x, int y)
    {
        if (_wantsBig || _mouse.X == x && _mouse.Y == y)
            return;
        _mouse = new Point(x, y);
        Point(At(x, y));
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_age < DarkMs + 200 || _closing >= 0)
            return;
        if (_wantsBig)
        {
            _wantsBig = false;
            Game1.playSound("smallSelect");
            return;
        }
        Take(At(x, y), x, y);
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (_age < DarkMs + 200)
            return;
        if (_wantsBig)
            _wantsBig = false;
        else
            Leave();
    }

    private void Take(int what, int x, int y)
    {
        switch (what)
        {
            case Close: Leave(); return;
            case Before: Turn(-1); return;
            case After: Turn(1); return;
            case Lamp:
                _lampOn = !_lampOn;
                Game1.playSound(_lampOn ? "fireball" : "smallSelect");
                return;
            case Scope: Sing(); return;
            case Friend:
                _hop = 1f;
                Burst(new Vector2(_scene.Middle - 10, _scene.GroundAt(_scene.Middle) - 28), Here.Couple ? CloudBit.HeartSmall : CloudBit.Note, 5, 15f);
                Game1.playSound(Here.Couple ? "dwop" : "smallSelect");
                return;
            case Tree:
                _shake = 1f;
                Game1.playSound("leafrustle");
                return;
            case Village:
                int window = WindowAt(x, y);
                if (window >= 0 && !_dark.Remove(window))
                    _dark.Add(window);
                Game1.playSound("smallSelect");
                return;
            case Comet:
                Burst(CometNow(_age - _cometFrom), CloudBit.Sparkle, 10, 26f);
                _cometFrom = -1;
                Game1.playSound("shiny4");
                return;
        }
        if (what is >= 0 and < SkyFigure.Full && what < Here.Page.Stars.Count)
        {
            _cardStar = what;
            _wantsBig = true;
            Game1.playSound("bigSelect");
        }
        else if (what == Nothing && Here.Page.IsFull && IsOnFigure(x, y))
        {
            Sing();
        }
    }

    private bool IsOnFigure(int x, int y)
    {
        var box = new Rectangle((int)((_scene.Middle - SkyFigure.Wide * _unit / 2f) * _px), (int)((_scene.Height * 0.355f - SkyFigure.Tall * _unit / 2f) * _px), (int)(SkyFigure.Wide * _unit * _px), (int)(SkyFigure.Tall * _unit * _px));
        return box.Contains(x, y);
    }

    private void Sing()
    {
        if (Here.Page.Stars.Count == 0)
        {
            Game1.playSound("cancel");
            return;
        }
        _song = _age + 120;
        _sung = 0;
    }

    private void Turn(int step)
    {
        if (_pieces.Count < 2)
            return;
        int next = _at + step;
        if (next < 0 || next >= _pieces.Count)
        {
            // around the sky: the other side comes from where one was looking
            next = (next + _pieces.Count) % _pieces.Count;
            _view = next - step;
        }
        _at = next;
        _over = _cardStar = Nothing;
        _card = _big = 0f;
        _wantsBig = false;
        _song = -1;
        if (Here.Since < 0)
            Here.Since = _age + NextSkyMs;
        Connect();
        Game1.playSound("shwip");
    }

    private void Leave()
    {
        if (_closing >= 0)
            return;
        _closing = _age;
        Game1.playSound("bigDeSelect");
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_closing >= 0)
            return;
        bool Means(InputButton[] keys, Keys arrow) => key == arrow || Game1.options.doesInputListContain(keys, key);
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            if (_wantsBig)
                _wantsBig = false;
            else
                Leave();
            return;
        }
        if (Game1.options.SnappyMenus && !Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            base.receiveKeyPress(key);
            return;
        }
        if (key is Keys.Tab or Keys.PageDown || Means(Game1.options.moveDownButton, Keys.Down))
            Turn(1);
        else if (key == Keys.PageUp || Means(Game1.options.moveUpButton, Keys.Up))
            Turn(-1);
        else if (Means(Game1.options.moveRightButton, Keys.Right))
            Step(1);
        else if (Means(Game1.options.moveLeftButton, Keys.Left))
            Step(-1);
        else if ((key is Keys.Enter or Keys.Space || Game1.options.doesInputListContain(Game1.options.actionButton, key)) && _over != Nothing)
        {
            if (_wantsBig)
                _wantsBig = false;
            else
                Take(_over, 0, 0);
        }
    }

    /// <summary>With the keys, one goes over the stars in the order they were born.</summary>
    private void Step(int way)
    {
        int count = Math.Min(Here.Page.Stars.Count, SkyFigure.Full);
        if (count == 0)
            return;
        int from = _over is >= 0 and < SkyFigure.Full ? _over : way > 0 ? -1 : count;
        _over = Nothing;
        Point((from + way + count) % count);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b is Buttons.LeftShoulder or Buttons.LeftTrigger)
            Turn(-1);
        else if (b is Buttons.RightShoulder or Buttons.RightTrigger)
            Turn(1);
        else if (b == Buttons.Y)
            Sing();
        else
            base.receiveGamePadButton(b);
    }

    public override bool overrideSnappyMenuCursorMovementBan() => false;

    // ------------------------------------------------------------------ closing
    protected override void cleanupBeforeExit()
    {
        SkyTune.StopMusic();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        SkyTune.StopMusic();
        base.emergencyShutDown();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SkyTune.StopMusic();
        _scene.Dispose();
        _ramp.Dispose();
        foreach (Piece piece in _pieces)
        {
            piece.Painting?.Dispose();
            foreach (Texture2D? photo in piece.Photos.Values)
                photo?.Dispose();
        }
        foreach (BlendState? light in _light)
            light?.Dispose();
    }

    /// <summary>The dark that clears when the sky is closed.</summary>
    internal static void DrawLeaving(SpriteBatch b)
    {
        double since = Now - _leftAt;
        if (since is >= 0 and < LeaveMs && Game1.activeClickableMenu == null)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Deep * (float)(1 - since / LeaveMs));
    }

    // ------------------------------------------------------------------ drawing
    private static float Ease(float t) => t * t * (3f - 2f * t);

    private float Since(double from, double length) => (float)Math.Clamp((_age - from) / length, 0, 1);

    public override void draw(SpriteBatch b)
    {
        if (_disposed)
            return;
        var all = new Rectangle(0, 0, width, height);
        if (_age < DarkMs)
        {
            b.Draw(Game1.staminaRect, all, Deep * Since(0, DarkMs));
            drawMouse(b);
            return;
        }

        double now = Now;
        float look = 1f - MathF.Pow(1f - Since(DarkMs, TiltMs), 3f), tilt = MathF.Round((1f - look) * Tilt * _px) / _px;
        b.Draw(Game1.staminaRect, all, Deep);
        DrawAir(b, tilt * 0.3f, now);
        for (int i = 0; i < _pieces.Count; i++)
        {
            float shift = (i - _view) * _scene.Width;
            if (MathF.Abs(shift) < _scene.Width * 0.92f)
                DrawPiece(b, _pieces[i], i, shift, tilt * 0.3f, now);
        }
        DrawComet(b, now);
        DrawLand(b, tilt * 0.62f, now);
        DrawHill(b, tilt, now);
        DrawFalling(b, now);
        DrawTree(b, tilt * 1.15f, now);
        DrawSparks(b);

        DrawWords(b, now);
        DrawButtons(b, now);
        DrawCard(b);
        float dark = Math.Max(1f - Since(DarkMs, ClearMs), _closing >= 0 ? Since(_closing, CloseMs) : 0f);
        if (dark > 0f)
            b.Draw(Game1.staminaRect, all, Deep * dark);
        drawMouse(b);
    }

    private void DrawAir(SpriteBatch b, float tilt, double now)
    {
        // the painting goes on as in a mirror at both sides, so one can turn around without finding its edge
        float turned = _view * _scene.Width * 0.45f;
        int first = (int)MathF.Floor(turned / _scene.Width);
        float glow = 1f - _lamp;
        for (int tile = first; tile <= first + 1; tile++)
        {
            var at = new Vector2(MathF.Round(tile * _scene.Width - turned) * _px, -tilt * _px);
            SpriteEffects flip = (tile & 1) != 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            b.Draw(_scene.Air, at, null, Color.White, 0f, Vector2.Zero, _px, flip, 1f);
            if (glow > 0.02f)                       // without the lantern the eyes get used to the dark
                b.Draw(_scene.Air, at, null, new Color(0.34f * glow, 0.34f * glow, 0.4f * glow, 0f), 0f, Vector2.Zero, _px, flip, 1f);
        }

        if (_scene.Season == Season.Winter)
        {
            DrawCurtain(b, 0, new Color(120, 255, 200), 0.6f, 0.6f, tilt, now);
            DrawCurtain(b, 1, new Color(190, 140, 255), 0.52f, 2.4f, tilt, now);
        }
        else if (_scene.Season == Season.Spring)
        {
            DrawCurtain(b, 0, new Color(255, 150, 220), 0.24f, 1.2f, tilt, now);
        }

        int count = 78 + (int)(54 * glow);
        for (int i = 0; i < count; i++)
        {
            float x = (SkyCanvas.Dice(i, 5, 71) * _scene.Width - turned * (0.8f + 0.4f * SkyCanvas.Dice(i, 9, 71))) % _scene.Width;
            if (x < 0f)
                x += _scene.Width;
            float y = MathF.Pow(SkyCanvas.Dice(i, 6, 71), 1.25f) * _scene.Horizon * 0.94f, beat = 0.5f + 0.5f * MathF.Sin((float)now * (0.0011f + 0.0018f * SkyCanvas.Dice(i, 7, 71)) + i * 2.4f);
            var at = new Vector2((int)x, (int)(y - tilt)) * _px;
            if (i % 9 == 0)
                SkyInk.Star(b, at, SkyInk.Small, i % 2 == 0, 0.35f + 0.5f * beat, _px, now, i);
            else
                SkyInk.Dot(b, at, new Color(255, 248, 232) * (0.22f + 0.7f * beat * beat), _px);
        }
    }

    /// <summary>A curtain of northern lights, that waves.</summary>
    private void DrawCurtain(SpriteBatch b, int number, Color tone, float strength, float phase, float tilt, double now)
    {
        float t = (float)now * 0.00022f, tall = _scene.Horizon;
        for (int x = 0; x < _scene.Width; x += 2)
        {
            float foot = tall * (0.4f + 0.12f * number) + MathF.Sin(x * 0.021f + phase + t * 2f) * tall * 0.11f + MathF.Sin(x * 0.053f + phase * 2f - t * 3.1f) * tall * 0.045f;
            float up = tall * (0.26f + 0.1f * MathF.Sin(x * 0.031f + phase + t * 2.6f)), light = strength * (0.4f + 0.6f * SkyCanvas.Noise(x / 7f + number * 30f + t * 9f, 0.3f, 91));
            b.Draw(_ramp, new Rectangle(x * _px, (int)(foot - up - tilt) * _px, 2 * _px, (int)up * _px), tone * light);
        }
    }

    private void DrawPiece(SpriteBatch b, Piece piece, int number, float shift, float tilt, double now)
    {
        bool here = number == _at;
        int count = Math.Min(piece.Page.Stars.Count, SkyFigure.Full);
        double since = piece.Since < 0 ? -1 : _age - piece.Since;
        var corner = new Vector2(0f, -MathF.Round(tilt) * _px);

        if (piece.Page.IsFull)
        {
            piece.Painting ??= SkyScene.PaintFigure(piece.Figure, _unit);
            float shown = (float)Math.Clamp((since - SkyFigure.Full * StarMs - 260) / PaintMs, 0, 1) * (0.86f + 0.14f * MathF.Sin((float)now * 0.0014f));
            var at = new Vector2(MathF.Round(_scene.Middle + shift - SkyFigure.Wide / 2f * _unit), MathF.Round(_scene.Height * 0.355f - SkyFigure.Tall / 2f * _unit));
            if (shown > 0f)
                b.Draw(piece.Painting, corner + at * _px, null, Color.White * shown, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);
        }

        for (int i = 0; i < piece.Figure.Lines.Length; i++)
        {
            (int from, int to) = piece.Figure.Lines[i];
            if (from < count && to < count)
            {
                float shown = (float)Math.Clamp((since - Math.Max(from, to) * StarMs - 60) / LineMs, 0, 1);
                float light = (float)((now / 4600 + i * 0.17) % 1) * 2.4f - 0.5f;
                if (shown > 0f)
                    SkyInk.Line(b, corner, Spot(piece, from, shift), Spot(piece, to, shift), _px, new Color(206, 220, 255) * 0.66f, shown, false, light);
            }
            else
            {
                SkyInk.Line(b, corner, Spot(piece, from, shift), Spot(piece, to, shift), _px, new Color(150, 160, 220) * (0.24f * (float)Math.Clamp(since / 900, 0, 1)), 1f, true);
            }
        }

        for (int i = 0; i < SkyFigure.Full; i++)
        {
            Vector2 at = corner + (Spot(piece, i, shift) + new Vector2(0.5f)) * _px;
            bool pointed = here && _over == i;
            if (i >= count)
            {
                float dim = (float)Math.Clamp(since / 900, 0, 1) * (pointed ? 1f : 0.42f + 0.2f * MathF.Sin((float)now * 0.0024f + i));
                SkyInk.Dot(b, at - new Vector2(_px / 2f), new Color(200, 210, 255) * dim, _px);
                if (pointed)
                    SkyInk.Star(b, at, SkyInk.Small, true, 0.4f, _px, now, i);
                continue;
            }
            double lit = since - i * StarMs;
            if (lit < 0)
                continue;
            float pop = (float)Math.Max(0, 1 - lit / 320), sung = 0f;
            if (here && _song >= 0)
            {
                double note = _age - _song - SkyTune.StartOf(i);
                sung = note is >= 0 and < 520 ? 1f - (float)note / 520f : 0f;
            }
            float grown = 1f + pop * 1.5f + sung * 0.9f + (pointed ? 0.35f : 0f);
            SkyInk.Star(b, at, pointed || sung > 0f ? SkyInk.Large : SkyInk.SizeOf(i), SkyInk.IsCold(piece.Page.Stars[i].Kind), 1f, _px * grown, now, i, sung * 0.5f);
        }

        // the small ones that came after the twelfth, scattered around the figure
        int extras = Math.Min(piece.Page.Extra, 40);
        for (int i = 0; i < extras && since > 600; i++)
        {
            float way = SkyCanvas.Dice(i, 12, 7) * MathF.Tau, far = 0.62f + 0.42f * SkyCanvas.Dice(i, 13, 7);
            var at = new Vector2((int)(_scene.Middle + shift + MathF.Cos(way) * far * SkyFigure.Wide * _unit * 0.62f), (int)(_scene.Height * 0.36f + MathF.Sin(way) * far * SkyFigure.Tall * _unit * 0.6f));
            if (at.Y > 3f)
                SkyInk.Star(b, corner + at * _px, SkyInk.Small, i % 3 == 0, 0.8f, Math.Max(2f, _px * 0.75f), now, i + 20);
        }
    }

    private void DrawComet(SpriteBatch b, double now)
    {
        if (_cometFrom < 0)
            return;
        double age = _age - _cometFrom;
        for (int j = 18; j >= 0; j--)
        {
            double at = age - j * 16;
            if (at < 0 || at > 1000)
                continue;
            float fade = (float)Math.Min(1, Math.Min(at / 160, (1000 - at) / 240)) * (1f - j / 19f);
            Vector2 spot = CometNow(at);
            if (j == 0)
                SkyInk.Star(b, spot * _px, SkyInk.Medium, false, fade, _px, now, 1);
            else
                SkyInk.Dot(b, new Vector2((int)spot.X, (int)spot.Y) * _px, new Color(255, 244, 214) * (fade * 0.8f), _px);
        }
    }

    private void DrawLand(SpriteBatch b, float tilt, double now)
    {
        var corner = new Vector2(0f, -MathF.Round(tilt) * _px);
        b.Draw(_scene.Land, corner, null, Color.White, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);
        // the light on the water
        for (int i = 0; i < 26; i++)
        {
            float beat = MathF.Sin((float)now * (0.0012f + 0.0012f * SkyCanvas.Dice(i, 1, 33)) + i * 1.7f);
            if (beat < 0.3f)
                continue;
            var at = new Vector2((int)(_scene.Width * (0.3f + 0.34f * SkyCanvas.Dice(i, 2, 33))), _scene.Horizon + 1 + (int)(SkyCanvas.Dice(i, 3, 33) * 4));
            b.Draw(Game1.staminaRect, corner + at * _px, null, new Color(255, 244, 224) * ((beat - 0.3f) * 0.7f), 0f, Vector2.Zero, new Vector2(_px * 3, _px), SpriteEffects.None, 1f);
        }
        for (int i = 0; i < _scene.Windows.Count; i++)
        {
            if (_dark.Contains(i))
                continue;
            float warm = 0.86f + 0.14f * MathF.Sin((float)now * 0.0031f + i * 2.3f);
            Vector2 at = corner + new Vector2(_scene.Windows[i].X, _scene.Windows[i].Y) * _px;
            b.Draw(Game1.staminaRect, at - new Vector2(_px), null, new Color(255, 176, 84) * (0.16f * warm), 0f, Vector2.Zero, _px * 4f, SpriteEffects.None, 1f);
            b.Draw(Game1.staminaRect, at, null, new Color(255, 214, 120) * warm, 0f, Vector2.Zero, _px * 2f, SpriteEffects.None, 1f);
        }
    }

    private void DrawHill(SpriteBatch b, float tilt, double now)
    {
        var corner = new Vector2(0f, -tilt * _px);
        b.Draw(_scene.Hill, corner, null, Color.White, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);
        if (tilt > 0f)
            b.Draw(_scene.Hill, new Rectangle(0, height - (int)(tilt * _px) - _px, width, (int)(tilt * _px) + _px * 2), new Rectangle(0, _scene.Height - 1, _scene.Width, 1), Color.White);

        // the lantern, that breathes as fires do
        float flame = _lamp * (0.9f + 0.1f * MathF.Sin((float)now * 0.011f) * MathF.Sin((float)now * 0.0047f));
        var fire = new Vector2(_scene.Lantern.X, _scene.Lantern.Y - 5);
        if (flame > 0.02f)
        {
            b.Draw(_scene.Halo, corner + (fire + new Vector2(0.5f)) * _px, null, Color.White * flame, 0f, new Vector2(_scene.Halo.Width / 2f, _scene.Halo.Height / 2f), _px, SpriteEffects.None, 1f);
            b.Draw(Game1.staminaRect, corner + (fire - new Vector2(1f, 2f)) * _px, null, new Color(255, 226, 140) * flame, 0f, Vector2.Zero, new Vector2(3f, 5f) * _px, SpriteEffects.None, 1f);
            float jump = MathF.Round(MathF.Sin((float)now * 0.013f) * 0.6f);
            b.Draw(Game1.staminaRect, corner + (fire - new Vector2(0f, jump)) * _px, null, new Color(255, 255, 236) * flame, 0f, Vector2.Zero, new Vector2(1f, 2f + jump) * _px, SpriteEffects.None, 1f);
        }

        DrawCouple(b, corner, now);
        b.Draw(_scene.Grass, corner, null, Color.White, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);
    }

    /// <summary>The two of them, from behind, in the light of the moon and of the lantern.</summary>
    private void DrawCouple(SpriteBatch b, Vector2 corner, double now)
    {
        Piece piece = Here;
        float ground = (int)_scene.GroundAt(_scene.Middle) + 6, near = piece.Couple ? 1f : 0f;
        int level = (int)MathF.Round(_lamp * (_light.Length - 1));
        BlendState light = _light[level] ??= new BlendState
        {
            // the picture times a color, with its own edges: the only way to put the night on somebody dressed in many pieces
            ColorSourceBlend = Blend.BlendFactor, AlphaSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaDestinationBlend = Blend.InverseSourceAlpha,
            BlendFactor = Color.Lerp(new Color(112, 122, 178), new Color(236, 214, 204), level / (float)(_light.Length - 1))
        };
        b.End();
        b.Begin(SpriteSortMode.Deferred, light, SamplerState.PointClamp, null, null, null, Matrix.CreateScale(_px / 4f));
        float breath = MathF.Sin((float)now * 0.0016f) > 0.55f ? 1f : 0f, seen = 1f - Math.Min(1f, MathF.Abs(_view - _at) * 1.6f);
        Vector2 shift = corner * 4f / _px;
        if (piece.Body is { IsDisposed: false } body && seen > 0.02f)
        {
            var at = new Vector2(_scene.Middle - 17 + near + (16 - piece.Back.Width) / 2f, ground - piece.Back.Height + breath - MathF.Round(MathF.Sin(_hop * MathF.PI) * 5f));
            b.Draw(body, shift + at * 4f, piece.Back, Color.White * seen, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
        }
        Farmer me = Game1.player;
        bool before = FarmerRenderer.isDrawingForUI;
        FarmerRenderer.isDrawingForUI = true;
        me.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(12, 0, false, false), 12, new Rectangle(0, 64, 16, 32), shift + new Vector2(_scene.Middle + 1 - near, ground - 32 + (breath > 0f ? 0f : 1f)) * 4f, Vector2.Zero, 0.8f, 0, Color.White, 0f, 1f, me);
        FarmerRenderer.isDrawingForUI = before;
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);

        // now and then, a heart between a couple
        if (piece.Couple && seen > 0.9f)
        {
            float t = (float)(now % 5200 / 1700);
            if (t < 1f)
                CloudBits.Draw(b, CloudBit.HeartSmall, corner + new Vector2(_scene.Middle + MathF.Sin(t * 7f) * 2f, ground - 32f - t * 16f) * _px, Color.White * (1f - t * t), _px * 0.75f);
        }
        DrawWish(b, corner, ground, seen, now);
    }

    /// <summary>What the companion wishes for today, in a small cloud.</summary>
    private void DrawWish(SpriteBatch b, Vector2 corner, float ground, float seen, double now)
    {
        if (SkyMoments.WishOf(Here.Who) is not { } wish || SkyMoments.IsWishDone(Here.Who) || _age < DarkMs + TiltMs * 0.8)
            return;
        float shown = seen * Since(DarkMs + TiltMs * 0.8, 260) * (1f - _card * 0.7f);
        CloudSheet sheet = CloudSpeech.SheetFor(new Point(14, 13), wish.Mood, 1);
        Rectangle source = sheet.Breath((int)(now / 190));
        var middle = corner + new Vector2(_scene.Middle - 27, ground - 43f + MathF.Sin((float)now * 0.0019f) * 0.7f) * _px;
        for (int i = 1; i < CloudSheet.TailPuffs; i++)
        {
            Rectangle puff = sheet.Tail(i);
            b.Draw(sheet.Texture, corner + new Vector2(_scene.Middle - (i == 1 ? 16f : 12f), ground - (i == 1 ? 34f : 30f)) * _px, puff, Color.White * shown, 0f, new Vector2(puff.Width / 2f, puff.Height / 2f), 3f, SpriteEffects.None, 1f);
        }
        b.Draw(sheet.Texture, middle, source, Color.White * shown, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 3f, SpriteEffects.None, 1f);
        CloudIcons.Draw(b, wish.Picture, middle, 34, Color.White * shown);
    }

    /// <summary>Petals, leaves, flakes or fireflies. The clock says where they are.</summary>
    private void DrawFalling(SpriteBatch b, double now)
    {
        bool flies = _scene.Season == Season.Summer;
        int count = _scene.Season == Season.Winter ? 46 : flies ? 14 : 13;
        for (int i = 0; i < count; i++)
        {
            float a = SkyCanvas.Dice(i, 1, 201), c = SkyCanvas.Dice(i, 2, 201), way = (float)((now * (0.004f + 0.005f * a) + c * 900f) % (_scene.Height + 20));
            if (_scene.Season == Season.Winter)
            {
                var flake = new Vector2((a * _scene.Width * 1.2f + MathF.Sin((float)now * 0.0007f + i) * 7f) % _scene.Width, way - 8f);
                SkyInk.Dot(b, new Vector2((int)flake.X, (int)flake.Y) * _px, Color.White * (0.4f + 0.5f * c), i % 5 == 0 ? _px * 2f : _px);
            }
            else if (!flies)
            {
                // from the tree to the left, with the wind
                float x = _scene.Width * (0.78f + 0.2f * a) - way * (0.8f + 0.5f * c) + MathF.Sin((float)now * 0.0016f + i * 2f) * 5f, y = way * 0.92f + 8f;
                Color tone = Color.Lerp(_scene.LeafTones[1 + i % 2], new Color(70, 60, 110), 0.22f);
                bool open = MathF.Sin((float)now * 0.005f + i * 1.3f) > 0f;
                b.Draw(Game1.staminaRect, new Vector2((int)x, (int)y) * _px, null, tone, 0f, Vector2.Zero, new Vector2(open ? 2f : 1f, open ? 1f : 2f) * _px, SpriteEffects.None, 1f);
            }
        }

        int lights = flies ? 13 : _scene.Season == Season.Winter ? 0 : 5;
        if (_lamp < 0.4f && lights > 0)
            lights += 9;
        for (int i = 0; i < lights; i++)
        {
            float t = (float)now * (0.00016f + 0.00012f * SkyCanvas.Dice(i, 3, 210)) + i * 1.9f, blink = MathF.Max(0f, MathF.Sin((float)now * 0.0019f + i * 2.7f));
            var at = new Vector2((int)(_scene.Width * (0.5f + 0.44f * MathF.Sin(t * 1.3f + i))), (int)(_scene.Height * (0.83f + 0.09f * MathF.Sin(t * 2.1f + i * 2f))));
            SkyInk.Star(b, at * _px, SkyInk.Small, false, blink * 0.7f, _px * 0.8f, 0, 1);
            SkyInk.Dot(b, at * _px, new Color(226, 255, 150) * blink, _px);
        }
    }

    /// <summary>The old tree, that the wind moves more the higher it is.</summary>
    private void DrawTree(SpriteBatch b, float tilt, double now)
    {
        const int strip = 5;
        float reach = _scene.Leaves.Bottom + 8f;
        for (int y = 0; y < _scene.Height; y += strip)
        {
            float high = Math.Max(0f, 1f - y / reach);
            float wind = MathF.Round((MathF.Sin((float)now * 0.0011f + y * 0.055f) * 1.5f + MathF.Sin((float)now * 0.031f + y * 0.2f) * 2.6f * _shake) * high);
            int left = _scene.Leaves.X - 16;
            var source = new Rectangle(left, y, _scene.Width - left, Math.Min(strip, _scene.Height - y));
            b.Draw(_scene.Tree, new Vector2(left + wind + 1f, y - MathF.Round(tilt)) * _px, source, Color.White, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);
        }
    }

    private void DrawSparks(SpriteBatch b)
    {
        foreach (Spark spark in _sparks)
        {
            float t = (float)((_age - spark.Born) / 900);
            CloudBits.Draw(b, spark.Bit, (spark.At + spark.Way * (1f - (1f - t) * (1f - t)) - new Vector2(0f, spark.Bit == CloudBit.Sparkle ? 0f : t * 8f)) * _px, Color.White * (1f - t * t), Math.Max(2f, _px * 0.75f), spark.Way.X * t * 0.03f);
        }
    }

    // ------------------------------------------------------------------ the words
    private CloudText TextOf(string text, int widest, bool isLarge = false)
    {
        if (!_texts.TryGetValue((text, widest), out CloudText? words))
            _texts[(text, widest)] = words = CloudText.InRoom(text, widest, isLarge && height >= 700 ? _px * 3 / 2 : _px);
        return words;
    }

    private string Status()
    {
        Piece piece = Here;
        int count = piece.Page.Stars.Count;
        if (_over is >= 0 and < SkyFigure.Full && _over >= count)
            return I18n.Get("sky.unborn");
        string stars = piece.Page.IsFull
            ? piece.Page.Extra > 0 ? I18n.Get("sky.count.extra", new { count = piece.Page.Extra }) : I18n.Get("sky.count.full")
            : I18n.Get("sky.count", new { count, total = SkyFigure.Full });
        string wish = SkyMoments.IsWishDone(piece.Who) ? I18n.Get("sky.wish.done") : SkyMoments.WishOf(piece.Who) is { } today ? I18n.Get("sky.wish", new { wish = today.Text }) : I18n.Get("sky.wish.none");
        return stars + " " + wish;
    }

    /// <summary>Whose sky it is and what it holds, on a cloud of the night at the foot of the hill.</summary>
    private void DrawWords(SpriteBatch b, double now)
    {
        float shown = Since(DarkMs + 500, 500) * (1f - _big);
        if (shown <= 0f)
            return;
        int square = Math.Max(4, _px);
        CloudText title = TextOf(I18n.Get("sky.title", new { npcName = Here.Name }), width - (int)(260 * Grown), isLarge: true);
        CloudText status = TextOf(Status(), Math.Min((int)(860 * Grown), width - (int)(220 * Grown)));
        int wide = (int)(Math.Max(title.Width, status.Width) + 40 * Grown) / square * square, tall = (int)(title.Height + status.Height + 32 * Grown) / square * square;
        int x = (width - wide) / 2, foot = height - 6 * square - tall, y = foot + (int)((1f - Ease(shown)) * 40f * Grown);
        _plateTop = foot;
        CloudSheet sheet = CloudSpeech.SheetFor(new Point(wide / square, tall / square), CloudMood.Night, 1);
        Rectangle source = sheet.Breath((int)(now / 220));
        var corner = new Vector2(x - CloudSheet.Margin * square, y - CloudSheet.Margin * square);
        b.Draw(sheet.Texture, corner + new Vector2(0f, 2f * square), source, Color.Black * (0.25f * shown), 0f, Vector2.Zero, square, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, corner, source, Color.White * shown, 0f, Vector2.Zero, square, SpriteEffects.None, 1f);
        Color ink = CloudMoods.Ink(CloudMood.Night).Text;
        float between = 12f * Grown, free = (tall - title.Height - status.Height - between) / 2f;
        title.Draw(b, new Vector2(width / 2f, y + free + title.Height / 2f), new Color(255, 222, 140) * shown);
        status.Draw(b, new Vector2(width / 2f, y + free + title.Height + between + status.Height / 2f), ink * shown);
    }

    private void DrawButtons(SpriteBatch b, double now)
    {
        float shown = Since(DarkMs + 900, 400) * (1f - _big);
        if (shown <= 0f)
            return;
        void Button(Rectangle box, int id, Rectangle picture, Piece? toward)
        {
            float grown = (_over == id ? 1.12f : 1f) * Grown;
            CloudSheet sheet = CloudSpeech.SheetFor(new Point(toward == null ? 9 : 16, toward == null ? 8 : 15), CloudMood.Night, id % 3);
            Rectangle source = sheet.Breath((int)(now / 210) + id);
            var middle = new Vector2(box.Center.X, box.Center.Y + (toward == null ? 0f : MathF.Sin((float)now * 0.0017f + id) * 2f * Grown));
            b.Draw(sheet.Texture, middle, source, Color.White * shown, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f * grown, SpriteEffects.None, 1f);
            if (toward?.Body is { IsDisposed: false } body)
            {
                b.Draw(body, middle - new Vector2(0f, 8f * Grown), toward.Face, Color.White * shown, 0f, new Vector2(toward.Face.Width / 2f, toward.Face.Height / 2f), 3f * grown, SpriteEffects.None, 1f);
                middle.Y += 28f * Grown;
            }
            b.Draw(Game1.mouseCursors, middle, picture, Color.White * shown, 0f, new Vector2(picture.Width / 2f, picture.Height / 2f), (toward == null ? 4f : 3f) * grown, SpriteEffects.None, 1f);
        }

        Button(CloseBox, Close, new Rectangle(337, 494, 12, 12), null);
        if (_pieces.Count < 2)
            return;
        Button(BeforeBox, Before, new Rectangle(352, 495, 12, 11), _pieces[(_at - 1 + _pieces.Count) % _pieces.Count]);
        Button(AfterBox, After, new Rectangle(365, 495, 12, 11), _pieces[(_at + 1) % _pieces.Count]);
    }

    // ------------------------------------------------------------------ the photo of a star
    private Texture2D? PhotoOf(int star)
    {
        if (!Here.Photos.TryGetValue(star, out Texture2D? photo))
            Here.Photos[star] = photo = SkyMemory.PhotoOf(Game1.player, Here.Who, star) is { } kept ? SkyShot.Develop(kept) : null;
        return photo;
    }

    /// <summary>What is written under a photo: what it was, where and when.</summary>
    private (CloudText What, CloudText Where, CloudText When, float Tall) CardWords(SkyStar star, string title, int room, bool isLarge)
    {
        CloudText what = TextOf(title, room, isLarge), where = TextOf(PlaceNames.Name(star.Place) + ", " + Game1.getTimeOfDayString(star.Time), room), when = TextOf(WorldDate.ForDaysPlayed(star.Day).Localize(), room);
        return (what, where, when, what.Height + where.Height + when.Height + 58f * Grown);
    }

    private void DrawCard(SpriteBatch b)
    {
        float shown = Math.Max(Math.Clamp((_card - 0.2f) * 1.25f, 0f, 1f), _big);
        if (shown < 0.03f || _cardStar < 0 || _cardStar >= Here.Page.Stars.Count)
            return;
        SkyStar star = Here.Page.Stars[_cardStar];
        if (_big > 0.01f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Deep * (0.62f * _big));

        // beside its star, or in the middle of everything when it was touched
        int small = Math.Max(3, (int)MathF.Round(_px * 0.75f)), large = Math.Max(small, (int)Math.Min(width * 0.72f / SkyShot.Wide, (height - 210f * Grown) / SkyShot.Tall));
        float scale = _big > 0.01f ? MathHelper.Lerp(small, large, Ease(_big)) : small;
        if (_big > 0.985f)
            scale = large;
        string title = SkyKinds.TryGet(star.Kind, out SkyMoment moment) ? SkyMoments.Capital(moment.Text) : star.Kind;
        // the words of the small card and those of the large one are not broken in the same places: they change in the middle
        int edge = (int)(12 * Grown), side = (int)(28 * Grown), rim = (int)(4 * Grown);
        var few = CardWords(star, title, SkyShot.Wide * small + side * 2 - (int)(12 * Grown), isLarge: false);
        var all = _big > 0.01f ? CardWords(star, title, SkyShot.Wide * large + side * 2 - (int)(40 * Grown), isLarge: true) : few;
        (CloudText what, CloudText where, CloudText when, _) = _big > 0.5f ? all : few;
        float words = MathHelper.Lerp(few.Tall, all.Tall, Ease(_big)), read = _big is > 0.02f and < 0.98f ? MathF.Abs(_big * 2f - 1f) : 1f;
        float wide = SkyShot.Wide * scale + side * 2, tall = SkyShot.Tall * scale + edge + words;
        Vector2 at = (Spot(Here, _cardStar, 0f) + new Vector2(0.5f)) * _px;
        bool right = at.X < width / 2f;
        float lowest = _plateTop > 0 && _plateTop - tall - 10f * Grown > 16f ? _plateTop - tall - 10f * Grown : height - tall - 16f;
        float x = right ? at.X + 40f * Grown : at.X - 40f * Grown - wide, y = Math.Clamp(at.Y - tall / 2f, 16f, Math.Max(16f, lowest));
        x = Math.Clamp(x + (right ? -18f : 18f) * Grown * (1f - Ease(shown)), 12f, Math.Max(12f, width - wide - 12f));
        x = MathF.Round(MathHelper.Lerp(x, (width - wide) / 2f, Ease(_big)));
        y = MathF.Round(MathHelper.Lerp(y, (height - tall) / 2f, Ease(_big)));
        _cardBox = new Rectangle((int)x, (int)y, (int)wide, (int)tall);

        // the paper, as those of an instant camera
        Color paper = new Color(250, 243, 226) * shown, fold = new Color(214, 196, 164) * shown;
        b.Draw(Game1.staminaRect, new Rectangle(_cardBox.X + rim * 3 / 2, _cardBox.Y + rim * 5 / 2, _cardBox.Width, _cardBox.Height), Color.Black * (0.34f * shown));
        b.Draw(Game1.staminaRect, new Rectangle(_cardBox.X, _cardBox.Y + rim, _cardBox.Width, _cardBox.Height - 2 * rim), fold);
        b.Draw(Game1.staminaRect, new Rectangle(_cardBox.X + rim, _cardBox.Y, _cardBox.Width - 2 * rim, _cardBox.Height), fold);
        b.Draw(Game1.staminaRect, new Rectangle(_cardBox.X + rim, _cardBox.Y + rim, _cardBox.Width - 2 * rim, _cardBox.Height - 2 * rim), paper);
        var picture = new Rectangle(_cardBox.X + side, _cardBox.Y + edge + rim, (int)(SkyShot.Wide * scale), (int)(SkyShot.Tall * scale));
        b.Draw(Game1.staminaRect, new Rectangle(picture.X - rim / 2, picture.Y - rim / 2, picture.Width + rim, picture.Height + rim), new Color(92, 70, 62) * shown);
        if (PhotoOf(_cardStar) is { IsDisposed: false } photo)
        {
            b.Draw(photo, picture, Color.White * shown);
        }
        else
        {
            // no photo of that day: a small night with what it was about
            b.Draw(_scene.Air, picture, new Rectangle(0, 0, SkyShot.Wide, SkyShot.Tall), Color.White * shown);
            if (moment != null)
                CloudIcons.Draw(b, moment.Picture, new Vector2(picture.Center.X, picture.Center.Y), (int)(20 * scale), Color.White * shown);
        }

        Color ink = new Color(82, 52, 44) * (shown * read);
        float row = picture.Bottom + 14f * Grown + what.Height / 2f, center = _cardBox.Center.X;
        what.Draw(b, new Vector2(center, row), ink);
        row += what.Height / 2f + 13f * Grown + where.Height / 2f;
        where.Draw(b, new Vector2(center, row), ink * 0.72f);
        row += where.Height / 2f + 10f * Grown + when.Height / 2f;
        when.Draw(b, new Vector2(center, row), ink * 0.72f);
    }
}
