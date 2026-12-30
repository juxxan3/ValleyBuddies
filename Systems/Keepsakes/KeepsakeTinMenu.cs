using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Keepsakes;

/// <summary>
/// The memory tin, open: twelve hollows lined with felt, one for each keepsake. A keepsake that was given shows itself,
/// who gave it and on which day; an empty hollow shows its shape and a hint of where a day together would leave it.
/// Mouse, keyboard and gamepad (the hollows are snappy components); the layout follows the window when it changes size.
/// </summary>
public sealed class KeepsakeTinMenu : IClickableMenu
{
    private const int Columns = 4, Rows = 3, Cell = 104, Gap = 12, Pad = 44, TitleTall = 84, FootTall = 64;
    private const int W = Pad * 2 + Columns * Cell + (Columns - 1) * Gap;
    private const int H = Pad + TitleTall + Rows * Cell + (Rows - 1) * Gap + FootTall + Pad / 2;
    private const int FirstId = 7400;

    private readonly KeepsakeEntry[] _entries = KeepsakeCatalog.Keepsakes().ToArray();
    private readonly Dictionary<string, KeepsakesModule.Found> _found;
    private readonly List<ClickableComponent> _slots = new();
    private readonly Texture2D _sheet;
    private int _hover = -1;
    private double _ageMs;

    public KeepsakeTinMenu(Farmer owner)
        : base(0, 0, W, H, showUpperRightCloseButton: true)
    {
        _found = KeepsakesModule.ReadCollection(owner);
        _sheet = Game1.content.Load<Texture2D>(KeepsakeCatalog.TextureName);
        Layout();
        Game1.playSound("bigSelect");
        if (Game1.options.SnappyMenus)
        {
            populateClickableComponentList();
            snapToDefaultClickableComponent();
        }
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Layout();

    /// <summary>v12.1.3 Always 1 on a computer. A phone is not as tall as this window, so there it is drawn as large as it fits.</summary>
    private static float Size => PhoneScreen.SizeFor(W, H);

    private void Layout()
    {
        (int wide, int tall) = PhoneScreen.View(Size);
        xPositionOnScreen = (wide - W) / 2;
        yPositionOnScreen = (tall - H) / 2;
        initializeUpperRightCloseButton();
        _slots.Clear();
        for (int i = 0; i < _entries.Length; i++)
        {
            int column = i % Columns, row = i / Columns;
            var bounds = new Rectangle(xPositionOnScreen + Pad + column * (Cell + Gap), yPositionOnScreen + Pad + TitleTall + row * (Cell + Gap), Cell, Cell);
            _slots.Add(new ClickableComponent(bounds, _entries[i].Key)
            {
                myID = FirstId + i,
                leftNeighborID = column > 0 ? FirstId + i - 1 : -1,
                rightNeighborID = column < Columns - 1 && i + 1 < _entries.Length ? FirstId + i + 1 : -1,
                upNeighborID = row > 0 ? FirstId + i - Columns : -1,
                downNeighborID = i + Columns < _entries.Length ? FirstId + i + Columns : -1,
            });
        }

        allClickableComponents = null;
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = _slots.Count > 0 ? _slots[0] : null;
        if (currentlySnappedComponent != null)
            snapCursorToCurrentSnappedComponent();
    }

    public override void populateClickableComponentList()
    {
        allClickableComponents = new List<ClickableComponent>(_slots);
        if (upperRightCloseButton != null)
            allClickableComponents.Add(upperRightCloseButton);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        _ageMs += time.ElapsedGameTime.TotalMilliseconds;
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true) =>
        base.receiveLeftClick(PhoneScreen.In(x, Size), PhoneScreen.In(y, Size), playSound);

    public override void performHoverAction(int x, int y)
    {
        (x, y) = (PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        base.performHoverAction(x, y);
        int over = -1;
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].containsPoint(x, y))
                over = i;
        }

        if (over != _hover && over >= 0)
            Game1.playSound(_found.ContainsKey(_entries[over].Key) ? "smallSelect" : "shiny4");
        _hover = over;
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * .5f);
        float phone = Size;
        PhoneScreen.Open(b, phone);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, W, H, Color.White);
        int cx = xPositionOnScreen + W / 2;
        SpriteText.drawStringHorizontallyCenteredAt(b, I18n.Get("keepsake.tin.title"), cx, yPositionOnScreen + Pad - 8);

        for (int i = 0; i < _slots.Count; i++)
            DrawHollow(b, i);

        string progress = I18n.Get("keepsake.tin.progress", new { found = _found.Count, total = _entries.Length });
        Vector2 size = Game1.smallFont.MeasureString(progress);
        float scale = Math.Min(1f, (W - Pad * 2) / Math.Max(1f, size.X));
        Utility.drawTextWithShadow(b, progress, Game1.smallFont, new Vector2(cx - size.X * scale / 2f, yPositionOnScreen + H - FootTall - 4), Game1.textColor, scale);

        base.draw(b);
        PhoneScreen.Close(b, phone);
        if (_hover >= 0)
            DrawNote(b, _entries[_hover]);
        drawMouse(b);
    }

    /// <summary>One hollow: felt, then the keepsake or its shadow. The hollow under the pointer rises a little, and what was found glints in turn.</summary>
    private void DrawHollow(SpriteBatch b, int index)
    {
        KeepsakeEntry entry = _entries[index];
        Rectangle at = _slots[index].bounds;
        bool has = _found.ContainsKey(entry.Key);
        b.Draw(Game1.staminaRect, at, new Color(92, 54, 40));
        b.Draw(Game1.staminaRect, new Rectangle(at.X + 4, at.Y + 4, at.Width - 8, at.Height - 8), has ? new Color(66, 112, 142) : new Color(58, 84, 108));
        b.Draw(Game1.staminaRect, new Rectangle(at.X + 4, at.Y + 4, at.Width - 8, 6), Color.Black * .22f);
        b.Draw(Game1.staminaRect, new Rectangle(at.X + 4, at.Y + 4, 6, at.Height - 8), Color.Black * .16f);

        var source = new Rectangle(entry.Sprite % 8 * 16, entry.Sprite / 8 * 16, 16, 16);
        float lift = index == _hover ? -6f : 0f;
        var centre = new Vector2(at.Center.X, at.Center.Y + lift);
        if (has)
        {
            b.Draw(Game1.shadowTexture, new Vector2(at.Center.X, at.Bottom - 20), Game1.shadowTexture.Bounds, Color.White * .7f, 0f,
                new Vector2(Game1.shadowTexture.Bounds.Center.X, Game1.shadowTexture.Bounds.Center.Y), 3f, SpriteEffects.None, .86f);
            b.Draw(_sheet, centre, source, Color.White, 0f, new Vector2(8f, 8f), 5f, SpriteEffects.None, .88f);
            // a glint that walks from hollow to hollow
            double turn = _ageMs / 420.0 % Math.Max(1, _entries.Length);
            if ((int)turn == index)
            {
                float glow = (float)Math.Sin((turn - index) * Math.PI);
                b.Draw(Game1.mouseCursors, centre + new Vector2(18f, -22f), new Rectangle(359, 1437, 14, 14), Color.White * glow, 0f, new Vector2(7f, 7f), 2f + glow, SpriteEffects.None, .9f);
            }
        }
        else
        {
            b.Draw(_sheet, centre, source, Color.Black * .32f, 0f, new Vector2(8f, 8f), 5f, SpriteEffects.None, .88f);
        }
    }

    /// <summary>The note of a hollow: the name and who gave it and when, or a hint of where to look.</summary>
    private void DrawNote(SpriteBatch b, KeepsakeEntry entry)
    {
        if (_found.TryGetValue(entry.Key, out KeepsakesModule.Found from))
        {
            NPC? giver = Game1.getCharacterFromName(from.Giver, mustBeVillager: false);
            var date = new WorldDate { TotalDays = from.Day };
            string when = Utility.getDateStringFor(date.DayOfMonth, date.SeasonIndex, date.Year);
            string text = I18n.Get($"keepsake.{entry.Key}.desc") + "\n\n" + I18n.Get("keepsake.tin.from", new { name = giver?.displayName ?? from.Giver, date = when });
            drawHoverText(b, Game1.parseText(text, Game1.smallFont, 420), Game1.smallFont, boldTitleText: KeepsakeCatalog.NameOf(entry));
        }
        else
        {
            drawHoverText(b, Game1.parseText(I18n.Get($"keepsake.{entry.Key}.hint"), Game1.smallFont, 420), Game1.smallFont, boldTitleText: "???");
        }
    }
}
