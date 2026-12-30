using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What the painted rooms of the trades have in common. The painting is larger than what is always seen, so windows of any
/// shape are filled; everything that can be touched has a number and a box, and grows a little when it is pointed at; the
/// arrows go from one thing to the nearest one; the light comes up when it opens and goes down when it closes.
/// </summary>
internal abstract partial class PaintedRoom : IClickableMenu, IDisposable
{
    /// <summary>The part of a painting that is always seen, in squares of the art.</summary>
    internal const int Wide = 320, Tall = 180;
    protected const int Nothing = -1;
    private const int PaintLeft = 80, PaintTop = 40;

    /// <summary>How long it takes to close.</summary>
    protected virtual double DarkMs => 190;

    protected static readonly Color Dark = new(20, 8, 22);

    private struct Spark
    {
        internal Vector2 At, Way;
        internal double Born, Lasts;
        internal CloudBit Bit;
        internal Color Tint;
    }

    /// <summary>The side of a square of the art, in pixels of the interface.</summary>
    protected int Px = 4;
    protected int Left, Top, Over = Nothing;
    protected double Age;
    protected Point Mouse = new(-1, -1);
    protected readonly PaperSign Paper = new();

    private readonly List<int> _things = new();
    private readonly Dictionary<int, float> _swell = new();
    private readonly List<int> _swollen = new();
    private readonly List<Spark> _sparks = new();
    private double _leavingAt = -1;
    private Action? _after;
    private bool _isFinished;

    protected static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    protected bool IsLeaving => _leavingAt >= 0;

    /// <summary>How much of it has closed, from 0 to 1.</summary>
    protected float Leaving => !IsLeaving ? 0f : _leavingAt > Age ? 1f : (float)Math.Clamp((Age - _leavingAt) / DarkMs, 0, 1);

    protected PaintedRoom() : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height)
    {
    }

    // ------------------------------------------------------------------ what each room says of itself
    /// <summary>Everything that can be touched right now, the ones on top first.</summary>
    protected abstract void Tell(List<int> things);

    protected abstract Rectangle BoxOf(int id);

    /// <summary>Something was pressed, with a click, a key or a button.</summary>
    protected abstract void Do(int id);

    /// <summary>The room is about to close for good: whatever was halfway is finished here, once.</summary>
    protected virtual void Finish()
    {
    }

    // ------------------------------------------------------------------ where everything is
    protected virtual void Arrange()
    {
        int w = Game1.uiViewport.Width, h = Game1.uiViewport.Height;
        (xPositionOnScreen, yPositionOnScreen, width, height) = (0, 0, w, h);
        Px = Math.Max(2, Math.Min(w / Wide, h / Tall));
        Left = (w - Wide * Px) / 2;
        Top = (h - Tall * Px) / 2;
        Paper.Forget();
        Connect();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Arrange();

    protected Rectangle Box(int x, int y, int w, int h) => new(Left + x * Px, Top + y * Px, w * Px, h * Px);

    protected Vector2 Spot(float x, float y) => new(Left + x * Px, Top + y * Px);

    /// <summary>What can be touched has changed.</summary>
    protected void Connect()
    {
        const int near = ClickableComponent.SNAP_AUTOMATIC;
        _things.Clear();
        Tell(_things);
        allClickableComponents = new List<ClickableComponent>(_things.Count);
        foreach (int id in _things)
            allClickableComponents.Add(new ClickableComponent(BoxOf(id), "thing") { myID = id, leftNeighborID = near, rightNeighborID = near, upNeighborID = near, downNeighborID = near });
        if (Over != Nothing && !_things.Contains(Over))
            Over = Nothing;
    }

    protected bool IsThere(int id) => _things.Contains(id);

    protected int At(int x, int y)
    {
        foreach (int id in _things)
        {
            if (BoxOf(id).Contains(x, y))
                return id;
        }
        return Behind(x, y);
    }

    /// <summary>What there is at a point where no thing is: a place without a box of its own.</summary>
    protected virtual int Behind(int x, int y) => Nothing;

    // ------------------------------------------------------------------ the life of the room
    protected float SwellOf(int id) => _swell.GetValueOrDefault(id);

    /// <summary>What stays up without being pointed at: a tool in use, a page that is open.</summary>
    protected virtual bool IsUp(int id) => false;

    public override void update(GameTime time)
    {
        base.update(time);
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        Age += past;
        foreach (int id in _things)
        {
            if (!_swell.ContainsKey(id) && (id == Over || IsUp(id)))
                _swell[id] = 0f;
        }
        _swollen.Clear();
        _swollen.AddRange(_swell.Keys);
        foreach (int id in _swollen)
        {
            float goal = id == Over || IsUp(id) ? 1f : 0f, now = _swell[id] + (goal - _swell[id]) * (1f - MathF.Exp(-past * 0.016f));
            if (goal == 0f && now < 0.004f)
                _swell.Remove(id);
            else
                _swell[id] = now;
        }
        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            if (Age - _sparks[i].Born > _sparks[i].Lasts)
                _sparks.RemoveAt(i);
        }

        if (!IsLeaving || Age - _leavingAt < DarkMs)
            return;
        _leavingAt = double.MaxValue / 2;
        Action? after = _after;
        _after = null;
        if (after == null)
            exitThisMenuNoSound();
        else
            after();
    }

    /// <summary>The light goes down, and then the room closes or gives way to what comes next.</summary>
    protected void Leave(Action? then = null)
    {
        if (IsLeaving)
            return;
        _leavingAt = Age;
        _after = then;
    }

    /// <summary>Little pieces that fly out of a point.</summary>
    protected void Burst(Vector2 at, CloudBit bit, int count, float strength, Color? tint = null, double lasts = 900)
    {
        for (int i = 0; i < count; i++)
        {
            float way = i * MathF.Tau / count + 0.3f;
            _sparks.Add(new Spark { At = at, Way = new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f) * (strength * Px * (i % 2 == 0 ? 1f : 0.62f)), Born = Age, Lasts = lasts, Bit = bit, Tint = tint ?? Color.White });
        }
    }

    // ------------------------------------------------------------------ drawing
    /// <summary>The painting, and dark around it if the window is even larger.</summary>
    protected void DrawPainting(SpriteBatch b, Texture2D painting)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        b.Draw(painting, new Vector2(Left - PaintLeft * Px, Top - PaintTop * Px), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
    }

    protected void DrawSparks(SpriteBatch b)
    {
        foreach (Spark spark in _sparks)
        {
            float t = (float)((Age - spark.Born) / spark.Lasts);
            CloudBits.Draw(b, spark.Bit, spark.At + spark.Way * (1f - (1f - t) * (1f - t)) - new Vector2(0f, spark.Bit == CloudBit.Sparkle ? 0f : t * 9f * Px), spark.Tint * (1f - t * t), Math.Max(2f, Px * 0.9f), spark.Way.X * t * 0.006f);
        }
    }

    /// <summary>The light that comes up when it opens and goes down when it closes: the last thing to be drawn.</summary>
    protected void DrawDark(SpriteBatch b)
    {
        float dark = IsLeaving ? Leaving : 1f - (float)Math.Clamp((Age - 30) / DarkMs, 0, 1);
        if (dark > 0f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark * dark);
    }

    /// <summary>A loose piece of a sheet by its middle, with its shadow under it.</summary>
    protected static void DrawPiece(SpriteBatch b, Texture2D sheet, Rectangle piece, Vector2 middle, float size, float lift = 0f, float turn = 0f, SpriteEffects flip = SpriteEffects.None, float strength = 1f)
    {
        var origin = new Vector2(piece.Width / 2f, piece.Height / 2f);
        b.Draw(sheet, middle + new Vector2(size * 0.5f + lift * 0.4f, size + lift), piece, Color.Black * (0.3f * strength), turn, origin, size, flip, 1f);
        b.Draw(sheet, middle - new Vector2(0f, lift * 0.5f), piece, Color.White * strength, turn, origin, size, flip, 1f);
    }

    /// <summary>Everything that is drawn from here on is turned and stretched around a point, and that point goes somewhere else.</summary>
    protected static void Bend(SpriteBatch b, Vector2 around, float turn, Vector2 size, Vector2 to)
    {
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null, null,
            Matrix.CreateTranslation(-around.X, -around.Y, 0f) * Matrix.CreateRotationZ(turn) * Matrix.CreateScale(size.X, size.Y, 1f) * Matrix.CreateTranslation(to.X, to.Y, 0f));
    }

    protected static void Bend(SpriteBatch b, Vector2 around, float turn, float size, Vector2 to) => Bend(b, around, turn, new Vector2(size), to);

    protected static void Unbend(SpriteBatch b)
    {
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
    }

    protected static float Ease(float t) => t * t * (3f - 2f * t);

    /// <summary>A point on the grid of the window, so that the dots of a drawing stay sharp.</summary>
    protected static Vector2 Whole(Vector2 at) => new(MathF.Round(at.X), MathF.Round(at.Y));

    /// <summary>A rectangle of a single color, in squares of the room.</summary>
    protected void Fill(SpriteBatch b, float x, float y, float w, float h, Color color)
    {
        int left = (int)MathF.Round(Left + x * Px), top = (int)MathF.Round(Top + y * Px);
        b.Draw(Game1.staminaRect, new Rectangle(left, top, (int)MathF.Round(Left + (x + w) * Px) - left, (int)MathF.Round(Top + (y + h) * Px) - top), color);
    }

    // ------------------------------------------------------------------ saying no
    private int _shakes = Nothing;
    private double _shakeSince = -100000;

    protected void Shake(int id) => (_shakes, _shakeSince) = (id, Age);

    /// <summary>There is nothing to do there: it only shakes.</summary>
    protected void No(int id)
    {
        Game1.playSound("cancel");
        Shake(id);
    }

    /// <summary>How long ago something was shaken, in milliseconds.</summary>
    protected double SinceShake(int id) => id == _shakes ? Age - _shakeSince : 100000;

    /// <summary>How far aside something is because it has just been shaken, in pixels.</summary>
    protected float ShakeOf(int id) => SinceShake(id) is var since and < 320 ? MathF.Sin((float)since * 0.06f) * (1f - (float)since / 320f) * Px : 0f;

    // ------------------------------------------------------------------ words
    private readonly Dictionary<(string Text, int Widest, int Px), CloudText> _texts = new();
    private readonly Dictionary<(string Text, int Widest, int Px), float> _sizes = new();

    /// <summary>Words are measured once for each window, and grow with it.</summary>
    /// <param name="widest">In squares of the room.</param>
    protected CloudText Words(string text, int widest)
    {
        if (_texts.TryGetValue((text, widest, Px), out CloudText? words))
            return words;
        if (_texts.Count > 120)
            _texts.Clear();
        return _texts[(text, widest, Px)] = CloudText.InRoom(text, widest * Px, Px);
    }

    /// <summary>Large letters by their middle, as large as they fit there.</summary>
    protected void DrawLarge(SpriteBatch b, string text, Vector2 middle, float wanted, int widest, int tallest, Color tone, Color edge, int shown = 999)
    {
        if (!_sizes.TryGetValue((text, widest, Px), out float size))
        {
            if (_sizes.Count > 60)
                _sizes.Clear();
            _sizes[(text, widest, Px)] = size = DuoInk.Fitting(text, wanted * Px / 4f, widest * Px, tallest * Px);
        }
        int wide = DuoInk.Letters(null, text, 0, 0, size, tone, edge), high = DuoInk.LettersHeight(text, size), left = (int)(middle.X - wide / 2f), top = (int)(middle.Y - high / 2f), first = 6 * Px;
        if (left >= first)
        {
            DuoInk.Letters(b, text, left, top, size, tone, edge, shown);
            return;
        }
        // the game never begins a line outside of the window: when a sign goes out of it, all of it has to be pushed
        Bend(b, Vector2.Zero, 0f, 1f, new Vector2(left - first, 0f));
        DuoInk.Letters(b, text, first, top, size, tone, edge, shown);
        Unbend(b);
    }

    // ------------------------------------------------------------------ the board with its name
    private const double TitleMs = 3000;
    private const int BoardSide = 14;
    private static readonly Rectangle BoardPiece = new(110, 52, 94, 20);
    private float _titleSize;
    private int _titleOf;

    /// <summary>What is written on the board that comes down when the room opens, if there is one.</summary>
    protected string? Title;

    /// <summary>It comes down on its ropes, and goes up again.</summary>
    protected void DrawTitle(SpriteBatch b)
    {
        if (Title == null || Age > TitleMs + 500)
            return;
        var edge = new Color(86, 34, 22);
        if (_titleOf != Px)
            (_titleOf, _titleSize) = (Px, DuoInk.Fitting(Title, 1.4f * Px / 4f, width - 40 * Px, 19 * Px));
        int letters = DuoInk.Letters(null, Title, 0, 0, _titleSize, Color.White, edge), high = DuoInk.LettersHeight(Title, _titleSize), wide = Math.Max(BoardPiece.Width, letters / Px + 22);

        // a fall with a bounce, and up it goes
        float t = (float)Math.Clamp((Age - 120) / 620, 0, 1), fall = 1f - MathF.Pow(1f - t, 2f) * MathF.Abs(MathF.Cos(t * MathF.PI * 2f)), gone = (float)Math.Clamp((Age - TitleMs) / 420, 0, 1);
        float y = MathHelper.Lerp(-34f, 5f, fall - gone * gone * (fall + 0.2f)), x = (width / (float)Px - wide) / 2f;
        Texture2D bits = WardrobeModule.Art(WorkTable.BitsAsset);
        Vector2 at = Whole(new Vector2(x * Px, y * Px));
        Rope(9f);
        Rope(wide - 11f);
        b.Draw(Game1.staminaRect, new Rectangle((int)at.X + 2 * Px, (int)at.Y + 3 * Px, wide * Px, BoardPiece.Height * Px), Color.Black * 0.25f);
        for (int from = BoardSide - 1; from < wide - BoardSide + 1; from += BoardPiece.Width - 2 * BoardSide)
            Plank(from, BoardSide, Math.Min(BoardPiece.Width - 2 * BoardSide, wide - BoardSide + 1 - from));
        Plank(0, 0, BoardSide);
        Plank(wide - BoardSide, BoardPiece.Width - BoardSide, BoardSide);
        DuoInk.Letters(b, Title, (int)(at.X + (wide * Px - letters) / 2f), (int)(at.Y + (BoardPiece.Height * Px - high) / 2f), _titleSize, new Color(255, 244, 214), edge);

        void Rope(float from) => b.Draw(Game1.staminaRect, new Rectangle((int)(at.X + from * Px), 0, 2 * Px, Math.Max(0, (int)at.Y + Px)), new Color(196, 146, 84));

        void Plank(int to, int from, int part) =>
            b.Draw(bits, at + new Vector2(to * Px, 0f), new Rectangle(BoardPiece.X + from, BoardPiece.Y, part, BoardPiece.Height), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ how a work came out
    /// <summary>The star a step of a work deserves: gold, silver, copper or none.</summary>
    protected static int StarOf(float how) => how >= 0.85f ? 3 : how >= 0.5f ? 2 : how >= 0.12f ? 1 : 0;

    /// <summary>How it came out, in large letters that are written one by one.</summary>
    /// <param name="quality">0 ordinary, 1 silver, 2 gold, 3 the best there is.</param>
    protected void DrawOutcome(SpriteBatch b, string title, int quality, bool isLost, double since)
    {
        Color tone = isLost ? new Color(214, 190, 190) : quality switch { 1 => new Color(226, 236, 255), 0 => new Color(255, 240, 200), _ => new Color(255, 214, 104) }, edge = isLost ? new Color(70, 40, 48) : new Color(110, 48, 32);
        float room = Math.Max(1f, Px / 4f), larger = (quality > 2 ? 1.5f : 1.25f) * room;
        while (larger > 0.8f && DuoInk.Letters(null, title, 0, 0, larger, tone, edge) > width - 90 * Px)
            larger -= 0.1f * room;
        int wide = DuoInk.Letters(null, title, 0, 0, larger, tone, edge), letters = (int)Math.Max(0, (since - 200) / 34);
        if (letters > 0)
            DuoInk.Letters(b, title, (width - wide) / 2, (int)Spot(0f, 5f).Y, larger, tone, edge, letters);
    }

    /// <summary>What has been learnt: a golden thread that is wound around its spool.</summary>
    /// <param name="full">From 0 to 1.</param>
    protected void DrawSpool(SpriteBatch b, Rectangle bar, float full, float strength)
    {
        b.Draw(Game1.staminaRect, new Rectangle(bar.X - Px, bar.Y - Px, bar.Width + 2 * Px, bar.Height + 2 * Px), new Color(56, 26, 30) * strength);
        b.Draw(Game1.staminaRect, bar, new Color(110, 72, 56) * strength);
        int part = (int)(bar.Width * Math.Clamp(full, 0f, 1f));
        b.Draw(Game1.staminaRect, new Rectangle(bar.X, bar.Y, part, bar.Height), new Color(255, 214, 96) * strength);
        b.Draw(Game1.staminaRect, new Rectangle(bar.X, bar.Y + Px, part, Px), new Color(255, 240, 180) * strength);
        // the turns of the thread
        for (int x = 0; x < part; x += 3 * Px)
            b.Draw(Game1.staminaRect, new Rectangle(bar.X + x, bar.Y, Math.Max(1, Px / 2), bar.Height), new Color(196, 130, 40) * strength);
    }

    /// <summary>What comes out goes to the bag, or falls at your feet when there is no room for it.</summary>
    protected static void ToTheBag(Item? item)
    {
        if (item != null && Game1.player.addItemToInventory(item) is { } rest)
            Game1.createItemDebris(rest, Game1.player.getStandingPosition(), Game1.player.FacingDirection);
    }

    protected static readonly Rectangle BagPiece = new(257, 1436, 9, 13);
    protected const int RoundSide = 26;
    private static Texture2D? _round;

    /// <summary>A slice of a trunk, sanded, with a rim of gold: each of the things that can be done stands on one.</summary>
    private static Texture2D Round
    {
        get
        {
            if (_round is { IsDisposed: false })
                return _round;
            var pixels = new Color[RoundSide * RoundSide];
            const float middle = RoundSide / 2f - 0.5f;
            for (int y = 0; y < RoundSide; y++)
            {
                for (int x = 0; x < RoundSide; x++)
                {
                    float dx = x - middle, dy = y - middle, away = MathF.Sqrt(dx * dx + dy * dy);
                    if (away > 12.7f)
                        continue;
                    float light = (-dx - dy) / 24f;
                    pixels[y * RoundSide + x] = away > 11.6f ? new Color(52, 22, 26)
                        : away > 9.6f ? Color.Lerp(new Color(206, 138, 40), new Color(255, 226, 130), Math.Clamp(light + 0.5f, 0f, 1f))
                        : away > 8.8f ? new Color(96, 48, 34)
                        : (int)(away * 1.1f + Hash(x / 5, y / 5) % 3 * 0.2f) % 3 == 0 ? new Color(150, 92, 54) : Color.Lerp(new Color(172, 110, 66), new Color(206, 146, 92), Math.Clamp(light + 0.5f, 0f, 1f));
                }
            }
            return _round = CraftRegistry.ToTexture(pixels, RoundSide, RoundSide);
        }
    }

    /// <summary>The same number for the same square, every time: the grain of what is painted.</summary>
    protected static int Hash(int x, int y)
    {
        unchecked
        {
            uint n = (uint)(x * 374761393 + y * 668265263 + 1274126177);
            n = (n ^ (n >> 13)) * 1274126177u;
            return (int)((n ^ (n >> 16)) & 0xFFFF);
        }
    }

    /// <summary>The round of wood under one of the things that can be done.</summary>
    /// <param name="open">How far it has come up, from 0 to 1.</param>
    /// <returns>Where its middle is, and the size of a dot of what goes on it.</returns>
    protected (Vector2 Middle, float Size) DrawRound(SpriteBatch b, int id, float open, Color? tint = null)
    {
        Rectangle box = BoxOf(id);
        float swell = SwellOf(id), size = Px * (1f + 0.08f * swell) * open;
        var middle = new Vector2(box.Center.X + ShakeOf(id), box.Center.Y + (1f - open) * 14f * Px - swell * Px);
        var half = new Vector2(RoundSide / 2f);
        b.Draw(Round, middle + new Vector2(0f, 2f * Px), null, Color.Black * (0.4f * open), 0f, half, size, SpriteEffects.None, 1f);
        b.Draw(Round, middle, null, (tint ?? Color.White) * open, 0f, half, size, SpriteEffects.None, 1f);
        return (middle, size);
    }

    /// <summary>What a round of wood is for, written under it.</summary>
    /// <param name="widest">In squares of the room.</param>
    /// <param name="isOnTag">On a little tag of dark wood, where what is behind would not let it be read.</param>
    protected void DrawUnder(SpriteBatch b, int id, string label, int widest, float open, bool isOnTag = false)
    {
        CloudText words = Words(label, widest);
        Rectangle box = BoxOf(id);
        // two lines may not fall out of the window
        var under = new Vector2(box.Center.X, Math.Min(box.Bottom + (isOnTag ? 4f : 3f) * Px + words.Height / 2f, height - words.Height / 2f - (isOnTag ? 2.5f : 0.5f) * Px));
        if (isOnTag)
        {
            int wide = (int)MathF.Ceiling(words.Width / Px / 2f) * 2 + 8, tall = (int)MathF.Ceiling(words.Height / Px) + 4, x = (int)under.X - wide / 2 * Px, y = (int)(under.Y - tall / 2f * Px);
            void Board(int inset, int cut, Color color)
            {
                b.Draw(Game1.staminaRect, new Rectangle(x + (inset + cut) * Px, y + inset * Px, (wide - 2 * (inset + cut)) * Px, (tall - 2 * inset) * Px), color * open);
                b.Draw(Game1.staminaRect, new Rectangle(x + inset * Px, y + (inset + cut) * Px, cut * Px, (tall - 2 * (inset + cut)) * Px), color * open);
                b.Draw(Game1.staminaRect, new Rectangle(x + (wide - inset - cut) * Px, y + (inset + cut) * Px, cut * Px, (tall - 2 * (inset + cut)) * Px), color * open);
            }
            Board(0, 1, new Color(44, 18, 24));
            Board(1, 1, Color.Lerp(new Color(104, 56, 40), new Color(132, 74, 46), SwellOf(id)));
            b.Draw(Game1.staminaRect, new Rectangle(x + 2 * Px, y + Px, (wide - 4) * Px, Px), new Color(160, 98, 62) * open);
        }
        words.Draw(b, under + new Vector2(Math.Max(2f, Px / 2f)), Color.Black * (0.7f * open));
        words.Draw(b, under, Color.Lerp(new Color(244, 222, 184), new Color(255, 214, 96), SwellOf(id)) * open);
    }

    /// <summary>A wooden plank with words on it, that can be pressed.</summary>
    protected void DrawPlank(SpriteBatch b, int id, string label, int widest = 86)
    {
        if (!IsThere(id))
            return;
        Rectangle box = BoxOf(id);
        float swell = SwellOf(id);
        box.Y -= (int)(swell * Px);
        void Board(int inset, Color color) => b.Draw(Game1.staminaRect, new Rectangle(box.X + inset * Px, box.Y + inset * Px, box.Width - 2 * inset * Px, box.Height - 2 * inset * Px), color);
        b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + 2 * Px, box.Width, box.Height), Color.Black * 0.3f);
        Board(0, new Color(58, 24, 30));
        Board(1, Color.Lerp(new Color(206, 148, 88), new Color(244, 196, 126), swell));
        b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + Px, box.Width - 2 * Px, Px), new Color(255, 226, 164));
        b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Bottom - 3 * Px, box.Width - 2 * Px, 2 * Px), new Color(150, 94, 58));
        foreach (int x in new[] { box.X + 3 * Px, box.Right - 5 * Px })
            b.Draw(Game1.staminaRect, new Rectangle(x, box.Center.Y - Px, 2 * Px, 2 * Px), new Color(104, 58, 44));
        CloudText words = Words(label, widest);
        words.Draw(b, new Vector2(box.Center.X, box.Center.Y - Px / 2f), new Color(70, 32, 32));
    }

    // ------------------------------------------------------------------ things of the bag
    /// <summary>Something of the bag by its middle.</summary>
    /// <param name="size">Pixels of the window for each dot of its picture.</param>
    protected static void DrawItem(SpriteBatch b, Item item, Vector2 middle, float size, float strength = 1f) =>
        item.drawInMenu(b, Whole(middle) - new Vector2(32f), size / 4f, strength, 1f, StackDrawType.Hide, Color.White, drawShadow: false);

    /// <summary>The same with its shadow under it.</summary>
    protected void DrawItemUp(SpriteBatch b, Item item, Vector2 middle, float size, float high)
    {
        item.drawInMenu(b, Whole(middle + new Vector2(0.5f, 1f) * (Px + high)) - new Vector2(32f), size / 4f, 0.3f, 1f, StackDrawType.Hide, Color.Black, drawShadow: false);
        DrawItem(b, item, middle, size);
    }

    /// <summary>How a color looks under a light.</summary>
    protected static Color Under(Color light, Color color) => new(color.R * light.R / 255, color.G * light.G / 255, color.B * light.B / 255);

    /// <summary>A small number by its middle.</summary>
    protected static void DrawCount(SpriteBatch b, int count, Vector2 middle, float size, Color color)
    {
        size = Math.Max(2f, MathF.Floor(size));
        Utility.drawTinyDigits(count, b, Whole(middle - new Vector2(Utility.getWidthOfTinyDigitString(count, size), 7f * size) / 2f), size, 1f, color);
    }

    // ------------------------------------------------------------------ people
    private const double HopMs = 320;

    /// <summary>How high somebody is, in squares, who jumped a moment ago.</summary>
    protected float HopOf(double at) => Age - at is var since and >= 0 and < HopMs ? MathF.Round(MathF.Sin((float)(since / HopMs) * MathF.PI) * 5f) : 0f;

    /// <summary>The pictures of a walk of the farmer: away, to the right, towards us and to the left.</summary>
    private static readonly int[][] Walks = { new[] { 12, 13, 12, 14 }, new[] { 6, 7, 6, 8 }, new[] { 0, 1, 0, 2 }, new[] { 6, 7, 6, 8 } };

    /// <summary>How many squares of the room one square of a person takes.</summary>
    protected float Doll = 2f;

    /// <summary>The shade of somebody, by the point under their feet.</summary>
    protected void DrawShade(SpriteBatch b, Vector2 feet)
    {
        Point middle = Game1.shadowTexture.Bounds.Center;
        b.Draw(Game1.shadowTexture, feet - new Vector2(0f, Doll * Px), null, Color.White * 0.75f, 0f, new Vector2(middle.X, middle.Y), Doll * Px, SpriteEffects.None, 1f);
    }

    /// <summary>A neighbor, in squares as large as <see cref="Doll"/> says, by the point under their feet.</summary>
    /// <param name="facing">As the game counts them: 0 away from us, 1 right, 2 towards us, 3 left.</param>
    /// <param name="step">Which of the four pictures of their walk.</param>
    protected void DrawNeighbor(SpriteBatch b, NPC who, string? sheet, Vector2 feet, int facing, int step, float strength = 1f)
    {
        int wide = who.Sprite.SpriteWidth, tall = who.Sprite.SpriteHeight;
        // their sheets go towards us, right, away and left
        int side = facing switch { 0 => 2, 1 => 1, 3 => 3, _ => 0 };
        WardrobeModule.DrawInMenu(b, who, new Rectangle(step * wide, side * tall, wide, tall), feet - new Vector2(wide / 2f, tall) * (Doll * Px), Doll * Px, Color.White * strength, 1f, sheet);
    }

    /// <summary>The game only knows how to draw a farmer at one size, so the whole sheet is enlarged under the pencil.</summary>
    /// <param name="view">How everything else is being drawn, to go on with it.</param>
    /// <param name="isCarrying">With both arms up, holding something over the head.</param>
    protected void DrawFarmer(SpriteBatch b, Farmer who, Vector2 feet, int facing, int step, Matrix view, bool isCarrying = false)
    {
        int frame = Walks[facing][step];
        float size = Doll * Px / Game1.pixelZoom;
        Vector2 corner = feet - new Vector2(8f, 32f) * (Doll * Px);
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null, null, Matrix.CreateScale(size, size, 1f) * Matrix.CreateTranslation(corner.X, corner.Y, 0f) * view);
        bool before = FarmerRenderer.isDrawingForUI;
        FarmerRenderer.isDrawingForUI = true;
        who.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(frame, 0, secondaryArm: isCarrying, flip: facing == 3), frame, new Rectangle(frame % 6 * 16, frame / 6 * 32, 16, 32), Vector2.Zero, Vector2.Zero, 0.8f, facing, Color.White, 0f, 1f, who);
        FarmerRenderer.isDrawingForUI = before;
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null, null, view);
    }

    /// <summary>A pet asleep on its cushion, by the middle of it, in squares of the room.</summary>
    protected void DrawNap(SpriteBatch b, Pet? pet, Point spot)
    {
        // every pet of the game sleeps in the same two pictures of its sheet
        const int nap = 28;
        if (pet?.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        int wide = pet.Sprite.SpriteWidth, tall = pet.Sprite.SpriteHeight;
        if (((nap + 1) / (sheet.Width / wide) + 1) * tall > sheet.Height)
            return;
        Vector2 cushion = Spot(spot.X - 22f, spot.Y - 7f);
        b.Draw(ShopArt.Bits, new Vector2(MathF.Round(cushion.X), MathF.Round(cushion.Y)), ShopArt.Cushion, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(sheet, Spot(spot.X, spot.Y + 3f), Game1.getSourceRectForStandardTileSheet(sheet, nap + (int)(Age / 1000) % 2, wide, tall), Color.White, 0f, new Vector2(wide / 2f, tall), 2f * Px, SpriteEffects.None, 1f);
        for (int i = 0; i < 2; i++)
        {
            float t = (float)((Age / 2600 + i * 0.5) % 1);
            CloudBits.Draw(b, i == 0 ? CloudBit.Z : CloudBit.ZSmall, Spot(spot.X + 13f + MathF.Sin(t * 7f) * 3f, spot.Y - 20f - t * 17f), Color.White * Math.Min(1f, (1f - t) * 2.4f), Math.Max(2f, Px * 0.75f));
        }
    }

    // ------------------------------------------------------------------ touching
    /// <summary>Points at something, or at nothing.</summary>
    protected virtual void Point(int over)
    {
        if (over == Over)
            return;
        Over = over;
        if (over != Nothing)
            Game1.playSound("smallSelect");
    }

    public override void performHoverAction(int x, int y)
    {
        if (Mouse.X == x && Mouse.Y == y)
            return;
        Mouse = new Point(x, y);
        Point(IsLeaving ? Nothing : At(x, y));
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (!IsLeaving && At(x, y) is var id and not Nothing)
            Do(id);
    }

    /// <summary>The stick of a gamepad moves the cursor freely in these rooms, and the cross hops from one thing to the next.</summary>
    public override bool overrideSnappyMenuCursorMovementBan() => true;

    /// <summary>The game hands the buttons of a gamepad over as keys too: this tells a real key from one of those.</summary>
    internal static bool IsFromPad(Keys key) => Game1.options.gamepadControls && !Game1.input.GetKeyboardState().IsKeyDown(key);

    public override void receiveKeyPress(Keys key)
    {
        if (IsLeaving || key == Keys.None)
            return;
        bool Means(InputButton[] keys, Keys arrow) => key == arrow || Game1.options.doesInputListContain(keys, key);
        bool isPad = IsFromPad(key);
        GamePadState pad = isPad ? Game1.input.GetGamePadState() : default;
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            // Y and Start arrive here as well, and mean something else
            if (!isPad || pad.IsButtonDown(Buttons.B))
                GoBack();
            return;
        }
        if (isPad && !pad.IsButtonDown(Buttons.DPadUp) && !pad.IsButtonDown(Buttons.DPadRight) && !pad.IsButtonDown(Buttons.DPadDown) && !pad.IsButtonDown(Buttons.DPadLeft))
            return;
        int x = Means(Game1.options.moveRightButton, Keys.Right) ? 1 : Means(Game1.options.moveLeftButton, Keys.Left) ? -1 : 0, y = Means(Game1.options.moveDownButton, Keys.Down) ? 1 : Means(Game1.options.moveUpButton, Keys.Up) ? -1 : 0;
        if (x != 0 || y != 0)
        {
            Step(x, y);
            if (isPad && Over != Nothing)
            {
                Mouse = Hand;
                Game1.setMousePosition(Mouse.X, Mouse.Y, ui_scale: true);
            }
        }
        else if (!isPad && IsAction(key) && (Over != Nothing ? Over : Natural) is var id and not Nothing)
        {
            Do(id);
        }
    }

    protected static bool IsAction(Keys key) => key is Keys.Enter or Keys.Space || Game1.options.doesInputListContain(Game1.options.actionButton, key);

    /// <summary>What the action key does while nothing is pointed at.</summary>
    protected virtual int Natural => Nothing;

    /// <summary>Where the hand of who plays without a mouse is.</summary>
    protected virtual Point Hand => BoxOf(Over).Center;

    /// <summary>Escape, the menu button, B: one step back.</summary>
    protected abstract void GoBack();

    /// <summary>With the keys, one goes to whatever is nearest in that direction.</summary>
    protected virtual void Step(int x, int y)
    {
        if (Over == Nothing || !IsThere(Over))
        {
            if (_things.Count > 0)
                Point(_things[0]);
            return;
        }
        Point from = BoxOf(Over).Center;
        int best = Nothing;
        float least = float.MaxValue;
        foreach (int id in _things)
        {
            if (id == Over)
                continue;
            Point to = BoxOf(id).Center;
            float along = (to.X - from.X) * x + (to.Y - from.Y) * y, aside = Math.Abs((to.X - from.X) * y) + Math.Abs((to.Y - from.Y) * x);
            if (along > 6f && along + aside * 2f < least)
                (least, best) = (along + aside * 2f, id);
        }
        if (best != Nothing)
            Point(best);
    }

    public override bool readyToClose() => !IsLeaving;

    // ------------------------------------------------------------------ closing
    private void FinishOnce()
    {
        if (_isFinished)
            return;
        _isFinished = true;
        Finish();
    }

    protected override void cleanupBeforeExit()
    {
        FinishOnce();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        FinishOnce();
        base.emergencyShutDown();
    }

    public void Dispose() => FinishOnce();
}
