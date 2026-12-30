using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The passport of a travelling child: an open booklet. The left page tells who the child is and what the road has
/// given; the right page holds the stamps, one for every farm that hosted the child, each with its own shape, ink
/// and tilt. A double ring is a real farm of another player; a golden star is a merchant crown.
/// The stamp shapes are baked once on the CPU (no render targets) and thrown away with the menu.
/// </summary>
internal sealed class TravelPassportMenu : IClickableMenu
{
    private const int W = 1160, H = 640;
    private const int PerPage = 6, Columns = 3;
    private const int StampPixels = 48, StampScale = 3;
    private const int Shapes = 4;

    private static readonly Color[] Inks =
    {
        new(46, 74, 150), new(158, 44, 44), new(38, 112, 70), new(104, 58, 140), new(24, 116, 124), new(124, 78, 38),
    };

    private readonly string _childName;
    private readonly NPC? _child;
    private readonly List<TravelStamp> _stamps;
    private readonly int _trips, _farms, _gold, _crowns;
    private readonly Texture2D[] _shapes = new Texture2D[Shapes * 2];
    private readonly Texture2D _star;
    private readonly Rectangle[] _cells = new Rectangle[PerPage];
    private Rectangle _prev, _next, _leftPage, _rightPage;
    private int _page;
    private int _fresh = -1;       // the stamp that is being pressed down right now
    private double _freshMs;
    private string _hover = string.Empty;

    public TravelPassportMenu(string childNpcId, string childName, IEnumerable<TravelStamp> stamps)
        : base(0, 0, W, H, showUpperRightCloseButton: true)
    {
        _childName = childName;
        _child = Game1.getCharacterFromName(childNpcId, mustBeVillager: false);
        _stamps = stamps.Where(s => string.Equals(s.ChildNpcId, childNpcId, StringComparison.OrdinalIgnoreCase)).ToList();
        _trips = _stamps.Count(s => !s.Crown);
        _farms = _stamps.Where(s => !s.Crown).Select(s => s.Farm).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        _gold = _stamps.Where(s => !s.Crown).Sum(s => Math.Max(0, s.Gold));
        _crowns = _stamps.Count(s => s.Crown);
        for (int i = 0; i < _shapes.Length; i++)
            _shapes[i] = Bake((x, y) => ShapeInk(i % Shapes, i >= Shapes, x, y));
        _star = Bake(StarInk);
        _page = Math.Max(0, Pages - 1);                       // the newest stamps are the first thing seen
        if (_stamps.Count > 0)
        {
            _fresh = _stamps.Count - 1;                       // and the last one lands with a thump
            Game1.playSound("newRecipe");
        }
        Layout();
    }

    private int Pages => Math.Max(1, (_stamps.Count + PerPage - 1) / PerPage);

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Layout();

    /// <summary>v12.1.3 Always 1 on a computer. A phone is not as tall as this window, so there it is drawn as large as it fits.</summary>
    private static float Size => PhoneScreen.SizeFor(W, H);

    private void Layout()
    {
        (int wide, int tall) = PhoneScreen.View(Size);
        xPositionOnScreen = (wide - W) / 2;
        yPositionOnScreen = (tall - H) / 2;
        initializeUpperRightCloseButton();
        _leftPage = new Rectangle(xPositionOnScreen + 36, yPositionOnScreen + 36, 500, H - 72);
        _rightPage = new Rectangle(xPositionOnScreen + 540, yPositionOnScreen + 36, W - 576, H - 72);
        int cellW = (_rightPage.Width - 32) / Columns, cellH = 222;
        for (int i = 0; i < PerPage; i++)
            _cells[i] = new Rectangle(_rightPage.X + 16 + i % Columns * cellW, _rightPage.Y + 68 + i / Columns * cellH, cellW, cellH);
        _prev = new Rectangle(_rightPage.X + 20, _rightPage.Bottom - 56, 48, 44);
        _next = new Rectangle(_rightPage.Right - 68, _rightPage.Bottom - 56, 48, 44);
    }

    // ── Stamp shapes, baked on the CPU ───────────────────────────────────────

    private static Texture2D Bake(Func<int, int, bool> ink)
    {
        var data = new Color[StampPixels * StampPixels];
        for (int y = 0; y < StampPixels; y++)
        for (int x = 0; x < StampPixels; x++)
        {
            // a rubber stamp never prints clean: a few specks stay dry, always the same ones
            bool dry = (x * 7919 + y * 104729 + x * y * 31) % 17 == 0;
            data[y * StampPixels + x] = ink(x, y) && !dry ? Color.White : Color.Transparent;
        }
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, StampPixels, StampPixels);
        texture.SetData(data);
        return texture;
    }

    private static bool ShapeInk(int shape, bool real, int x, int y)
    {
        float dx = x - 23.5f, dy = y - 23.5f;
        float r = MathF.Sqrt(dx * dx + dy * dy);
        float ax = MathF.Abs(dx), ay = MathF.Abs(dy);
        switch (shape)
        {
            case 0:  // round postmark
                return (r <= 23 && r > 21) || (real && r <= 19.5f && r > 18.5f);
            case 1:  // rounded ticket
            {
                bool Box(float w, float h, float cut) => ax <= w && ay <= h && ax + ay <= w + h - cut;
                return (Box(23, 17, 5) && !Box(21, 15, 5)) || (real && Box(19, 13, 4) && !Box(18, 12, 4));
            }
            case 2:  // octagon
            {
                bool Oct(float s) => ax <= s && ay <= s && ax + ay <= s * 1.42f;
                return (Oct(23) && !Oct(21)) || (real && Oct(19) && !Oct(18));
            }
            default: // sun: a ring with short rays
            {
                double a = Math.Atan2(dy, dx);
                bool ray = r > 19.5f && r <= 23 && Math.Abs(Math.Sin(a * 8)) > .72;
                return ray || (r <= 19.5f && r > 17.5f) || (real && r <= 16 && r > 15);
            }
        }
    }

    private static bool StarInk(int x, int y)
    {
        float dx = x - 23.5f, dy = y - 23.5f;
        float r = MathF.Sqrt(dx * dx + dy * dy);
        double a = Math.Atan2(dy, dx) + Math.PI / 2;
        // a five-pointed star: the edge moves in and out five times around the circle
        double edge = 13.5 + 9 * Math.Pow(Math.Abs(Math.Cos(a * 2.5)), 1.6);
        return r <= edge;
    }

    private static int Hash(TravelStamp s)
    {
        unchecked
        {
            int h = 17;
            foreach (char c in s.Farm + "|" + s.Farmer)
                h = h * 31 + c;
            return (h * 31 + s.TotalDay) & 0x7fffffff;
        }
    }

    // ── Input ────────────────────────────────────────────────────────────────

    private void Turn(int by)
    {
        int wanted = Math.Clamp(_page + by, 0, Pages - 1);
        if (wanted == _page)
            return;
        _page = wanted;
        _fresh = -1;
        Game1.playSound("shwip");
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        (x, y) = (PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        base.receiveLeftClick(x, y, playSound);
        if (_prev.Contains(x, y))
            Turn(-1);
        else if (_next.Contains(x, y))
            Turn(1);
    }

    public override void receiveScrollWheelAction(int direction) => Turn(direction > 0 ? -1 : 1);

    public override void receiveKeyPress(Keys key)
    {
        base.receiveKeyPress(key);
        if (key == Keys.Left)
            Turn(-1);
        else if (key == Keys.Right)
            Turn(1);
    }

    /// <summary>Gamepad: shoulders or d-pad turn the page.</summary>
    public override void receiveGamePadButton(Buttons button)
    {
        base.receiveGamePadButton(button);
        if (button is Buttons.LeftShoulder or Buttons.DPadLeft)
            Turn(-1);
        else if (button is Buttons.RightShoulder or Buttons.DPadRight)
            Turn(1);
    }

    public override void performHoverAction(int x, int y)
    {
        (x, y) = (PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        base.performHoverAction(x, y);
        _hover = string.Empty;
        for (int i = 0; i < PerPage; i++)
        {
            int at = _page * PerPage + i;
            if (at >= _stamps.Count || !_cells[i].Contains(x, y))
                continue;
            var s = _stamps[at];
            _hover = s.Crown
                ? I18n.Get("grown_child.travel.passport.tip_crown", new { count = s.Kinds, date = DateOf(s) })
                : I18n.Get("grown_child.travel.passport.tip_farm", new { farm = s.Farm, farmer = s.Farmer, date = DateOf(s), count = s.Kinds, gold = s.Gold })
                  + (s.Real ? "\n" + I18n.Get("grown_child.travel.passport.tip_real") : string.Empty);
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (_fresh < 0)
            return;
        double before = _freshMs;
        _freshMs += time.ElapsedGameTime.TotalMilliseconds;
        if (before < 420 && _freshMs >= 420)
            Game1.playSound("woodyHit");                      // the stamp hits the paper
        if (_freshMs > 1400)
            _fresh = -1;
    }

    protected override void cleanupBeforeExit()
    {
        foreach (var shape in _shapes)
            shape.Dispose();
        _star.Dispose();
        base.cleanupBeforeExit();
    }

    // ── Drawing ──────────────────────────────────────────────────────────────

    private static string DateOf(TravelStamp s)
    {
        int total = Math.Max(0, s.TotalDay);
        return I18n.Get("grown_child.travel.passport.date", new
        {
            day = total % 28 + 1,
            season = Utility.getSeasonNameFromNumber(total / 28 % 4),
            year = total / 112 + 1,
        });
    }

    private static void Fill(SpriteBatch b, Rectangle area, Color color) => b.Draw(Game1.staminaRect, area, color);

    private static void Text(SpriteBatch b, string text, int x, int y, Color color, float scale = 1f)
        => b.DrawString(Game1.smallFont, text, new Vector2(x, y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, .9f);

    private static void Centered(SpriteBatch b, SpriteFont font, string text, Vector2 center, Color color, float rotation, float maxWidth, float scale)
    {
        Vector2 size = font.MeasureString(text);
        if (size.X <= 0)
            return;
        float fit = Math.Min(scale, maxWidth / size.X);
        b.DrawString(font, text, center, color, rotation, size / 2f, fit, SpriteEffects.None, .9f);
    }

    public override void draw(SpriteBatch b)
    {
        Fill(b, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * .55f);
        float phone = Size;
        PhoneScreen.Open(b, phone);

        // the cover (dark green cloth with a golden line), then two pages and the fold between them
        var cover = new Rectangle(xPositionOnScreen, yPositionOnScreen, W, H);
        Fill(b, new Rectangle(cover.X + 8, cover.Y + 10, W, H), Color.Black * .35f);
        Fill(b, cover, new Color(28, 70, 58));
        Fill(b, new Rectangle(cover.X + 10, cover.Y + 10, W - 20, H - 20), new Color(212, 172, 84));
        Fill(b, new Rectangle(cover.X + 14, cover.Y + 14, W - 28, H - 28), new Color(28, 70, 58));
        var paper = new Color(244, 232, 204);
        Fill(b, _leftPage, paper);
        Fill(b, _rightPage, paper);
        for (int i = 0; i < 6; i++)   // the shade of the fold
        {
            Fill(b, new Rectangle(_leftPage.Right - 6 - i * 5, _leftPage.Y, 5, _leftPage.Height), new Color(120, 96, 60) * (.20f - i * .03f));
            Fill(b, new Rectangle(_rightPage.X + i * 5, _rightPage.Y, 5, _rightPage.Height), new Color(120, 96, 60) * (.20f - i * .03f));
        }
        // faint ruled lines, like any travel paper
        var rule = new Color(150, 120, 80) * .16f;
        for (int y = _leftPage.Y + 250; y < _leftPage.Bottom - 30; y += 44)
            Fill(b, new Rectangle(_leftPage.X + 30, y + 38, _leftPage.Width - 70, 2), rule);

        DrawIdentity(b);
        DrawStamps(b);

        base.draw(b);
        PhoneScreen.Close(b, phone);
        if (_hover.Length > 0)
            drawHoverText(b, _hover, Game1.smallFont);
        drawMouse(b);
    }

    private void DrawIdentity(SpriteBatch b)
    {
        var ink = new Color(70, 50, 34);
        int x = _leftPage.X + 30, y = _leftPage.Y + 24;
        SpriteText.drawString(b, I18n.Get("grown_child.travel.passport.word"), x, y);
        Fill(b, new Rectangle(x, y + 58, _leftPage.Width - 70, 3), new Color(212, 172, 84));

        // the picture, in a little frame held by four corners
        var frame = new Rectangle(x, y + 80, 112, 148);
        Fill(b, frame, new Color(120, 96, 60));
        Fill(b, new Rectangle(frame.X + 4, frame.Y + 4, frame.Width - 8, frame.Height - 8), new Color(196, 214, 222));
        Texture2D? face = _child?.Portrait;
        if (face != null)
        {
            // the child's own portrait, as in any passport
            b.Draw(face, new Rectangle(frame.X + 4, frame.Y + 22, frame.Width - 8, frame.Width - 8), new Rectangle(0, 0, 64, 64), Color.White);
        }
        else if (_child?.Sprite?.Texture != null)
        {
            // head and shoulders of the child's own figure, looking at the reader
            b.Draw(_child.Sprite.Texture, new Vector2(frame.X + 8, frame.Y + 12), new Rectangle(0, 0, 16, 22), Color.White, 0f, Vector2.Zero, 6f, SpriteEffects.None, .9f);
        }
        Fill(b, new Rectangle(frame.X + 4, frame.Bottom - 8, frame.Width - 8, 4), new Color(120, 96, 60));

        int tx = frame.Right + 24;
        b.DrawString(Game1.dialogueFont, _childName, new Vector2(tx, frame.Y + 4), ink, 0f, Vector2.Zero,
            Math.Min(1f, (_leftPage.Right - tx - 40) / Math.Max(1f, Game1.dialogueFont.MeasureString(_childName).X)), SpriteEffects.None, .9f);
        Text(b, I18n.Get("grown_child.travel.passport.job"), tx, frame.Y + 60, ink * .8f);
        Text(b, I18n.Get("grown_child.travel.passport.from", new { farm = Game1.player.farmName.Value }), tx, frame.Y + 96, ink * .8f,
            Math.Min(1f, (_leftPage.Right - tx - 40) / Math.Max(1f, Game1.smallFont.MeasureString(I18n.Get("grown_child.travel.passport.from", new { farm = Game1.player.farmName.Value })).X)));

        int ly = _leftPage.Y + 256;
        void Line(string key, object tokens)
        {
            Text(b, I18n.Get(key, tokens), x, ly, ink);
            ly += 44;
        }
        Line("grown_child.travel.passport.trips", new { count = _trips });
        Line("grown_child.travel.passport.farms", new { count = _farms });
        Line("grown_child.travel.passport.gold", new { gold = Utility.getNumberWithCommas(_gold) });
        Line("grown_child.travel.passport.crowns", new { count = _crowns });

        // a row of little golden stars, one per crown (five at most: the number above says the rest)
        for (int i = 0; i < Math.Min(5, _crowns); i++)
            b.Draw(_star, new Vector2(x + i * 54, ly + 2), null, new Color(206, 150, 30), 0f, Vector2.Zero, 1f, SpriteEffects.None, .9f);

        string note = I18n.Get("grown_child.travel.passport.note");
        Text(b, Game1.parseText(note, Game1.smallFont, (int)((_leftPage.Width - 70) / .8f)), x, _leftPage.Bottom - 84, ink * .6f, .8f);
    }

    private void DrawStamps(SpriteBatch b)
    {
        var ink = new Color(70, 50, 34);
        Centered(b, Game1.dialogueFont, I18n.Get("grown_child.travel.passport.stamps"), new Vector2(_rightPage.Center.X, _rightPage.Y + 38), ink, 0f, _rightPage.Width - 60, 1f);

        if (_stamps.Count == 0)
        {
            string empty = Game1.parseText(I18n.Get("grown_child.travel.passport.empty", new { childName = _childName }), Game1.smallFont, _rightPage.Width - 120);
            Vector2 size = Game1.smallFont.MeasureString(empty);
            Text(b, empty, (int)(_rightPage.Center.X - size.X / 2), (int)(_rightPage.Center.Y - size.Y / 2), ink * .7f);
            return;
        }

        for (int i = 0; i < PerPage; i++)
        {
            int at = _page * PerPage + i;
            if (at >= _stamps.Count)
                break;
            DrawStamp(b, _stamps[at], _cells[i], at == _fresh);
        }

        Centered(b, Game1.smallFont, I18n.Get("grown_child.travel.passport.page", new { page = _page + 1, pages = Pages }),
            new Vector2(_rightPage.Center.X, _rightPage.Bottom - 34), ink * .8f, 0f, 300, 1f);
        if (_page > 0)
            b.Draw(Game1.mouseCursors, new Vector2(_prev.X, _prev.Y), new Rectangle(352, 495, 12, 11), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, .9f);
        if (_page < Pages - 1)
            b.Draw(Game1.mouseCursors, new Vector2(_next.X, _next.Y), new Rectangle(365, 495, 12, 11), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, .9f);
    }

    private void DrawStamp(SpriteBatch b, TravelStamp s, Rectangle cell, bool fresh)
    {
        int hash = Hash(s);
        Color color = s.Crown ? new Color(206, 150, 30) : Inks[hash % Inks.Length];
        float tilt = ((hash / 7 % 21) - 10) * .022f;
        var center = new Vector2(cell.Center.X + (hash / 3 % 9) - 4, cell.Y + 84 + (hash / 11 % 9) - 4);
        float scale = StampScale, alpha = .88f;
        if (fresh)
        {
            // the new stamp comes down from above, hits the paper and settles
            float t = (float)Math.Clamp(_freshMs / 420.0, 0, 1);
            if (t < 1)
            {
                scale *= 1.9f - .9f * t * t;
                alpha *= t;
            }
            else
                scale *= 1f + .08f * MathF.Max(0, 1 - (float)(_freshMs - 420) / 220f);
        }
        float k = scale / StampScale;
        Texture2D shape = s.Crown ? _star : _shapes[hash / 5 % Shapes + (s.Real ? Shapes : 0)];
        b.Draw(shape, center, null, color * alpha, tilt, new Vector2(StampPixels / 2f), scale, SpriteEffects.None, .9f);

        Vector2 Off(float dy) => center + new Vector2(-MathF.Sin(tilt) * dy, MathF.Cos(tilt) * dy) * k;
        if (s.Crown)
            Centered(b, Game1.smallFont, I18n.Get("grown_child.travel.passport.crown_stamp"), Off(78), color * alpha, tilt, 150 * k, .8f * k);
        else
        {
            int total = Math.Max(0, s.TotalDay);
            Centered(b, Game1.smallFont, s.Farm, Off(-22), color * alpha, tilt, 104 * k, .95f * k);
            Centered(b, Game1.smallFont, I18n.Get("grown_child.travel.passport.day", new { day = total % 28 + 1, season = Utility.getSeasonNameFromNumber(total / 28 % 4) }),
                Off(6), color * alpha, tilt, 104 * k, .72f * k);
            Centered(b, Game1.smallFont, I18n.Get("grown_child.travel.passport.year", new { year = total / 112 + 1 }), Off(30), color * alpha, tilt, 84 * k, .72f * k);
        }
        if (!fresh || _freshMs >= 420)
        {
            string under = s.Crown
                ? I18n.Get("grown_child.travel.passport.kinds", new { count = s.Kinds })
                : s.Gold > 0 ? I18n.Get("grown_child.travel.passport.earned", new { gold = Utility.getNumberWithCommas(s.Gold) })
                : I18n.Get("grown_child.travel.passport.stayed");
            Centered(b, Game1.smallFont, under, new Vector2(cell.Center.X, cell.Y + (s.Crown ? 204 : 178)), new Color(70, 50, 34) * .75f, 0f, cell.Width - 12, .75f);
        }
    }
}
