using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v10.0.0 A sheet of paper where the farmer writes a few lines of their own for the letter the travelling child carries.
/// The words are shown wrapped on the paper as they are typed; what cannot travel is refused here, before it ever leaves.
/// smallFont strictly at 1.0f, 0 RenderTarget2D, keyboard focus released in cleanupBeforeExit and emergencyShutDown.
/// </summary>
internal sealed class TravelNoteMenu : IClickableMenu
{
    private readonly Action<string?> _onDone;
    private readonly TextBox _box;
    private readonly string _title;
    private readonly string _hint;
    private readonly string _refused;
    private readonly string[] _labels;
    private readonly Rectangle[] _buttons = new Rectangle[3];
    private readonly Vector2[] _labelPos = new Vector2[3];

    private Rectangle _paper;
    private string _hintWrapped = string.Empty;
    private string _wrapped = string.Empty;
    private string _count = string.Empty;
    private Vector2 _caret;
    private string? _lastText;
    private bool _showRefused;
    private bool _done;
    private double _blink;

    /// <param name="onDone">Receives the cleaned note, an empty text for "no note", or null when the farmer cancels.</param>
    public TravelNoteMenu(string current, string childName, Action<string?> onDone)
        : base(0, 0, 720, 420, showUpperRightCloseButton: true)
    {
        _onDone = onDone;
        _title = I18n.Get("grown_child.travel.note.title", new { childName });
        _hint = I18n.Get("grown_child.travel.note.hint", new { max = TravelNoteFilter.MaxLength.ToString() });
        _refused = I18n.Get("grown_child.travel.note.refused");
        _labels = new[]
        {
            I18n.Get("grown_child.travel.note.btn_keep"),
            I18n.Get("grown_child.travel.note.btn_none"),
            Game1.content.LoadString("Strings\\UI:Cancel")
        };
        _box = new TextBox(Game1.content.Load<Texture2D>("LooseSprites\\textBox"), null, Game1.smallFont, Game1.textColor)
        {
            limitWidth = false,
            textLimit = TravelNoteFilter.MaxLength
        };
        _box.Text = TravelNoteFilter.Clean(current);
        _box.OnEnterPressed += _ => Finish(keep: true);
        Layout();
        _box.Selected = true;
        Game1.keyboardDispatcher.Subscriber = _box;
        Game1.playSound("shwip");
    }

    private void Layout()
    {
        int vw = Math.Max(320, Game1.uiViewport.Width), vh = Math.Max(300, Game1.uiViewport.Height);
        width = Math.Min(720, vw - 24);
        int inner = width - 56;
        _hintWrapped = Game1.parseText(_hint, Game1.smallFont, inner);
        int hintH = (int)Math.Ceiling(Game1.smallFont.MeasureString(_hintWrapped).Y);
        int line = Game1.smallFont.LineSpacing;
        int paperH = line * 5 + 28;
        height = Math.Min(vh - 24, 24 + Game1.dialogueFont.LineSpacing + 10 + hintH + 12 + paperH + 8 + line + 12 + 48 + 22);
        xPositionOnScreen = (vw - width) / 2;
        yPositionOnScreen = Math.Max(12, (vh - height) / 2);
        initializeUpperRightCloseButton();

        int x = xPositionOnScreen + 28;
        int y = yPositionOnScreen + 24 + Game1.dialogueFont.LineSpacing + 10 + hintH + 12;
        _paper = new Rectangle(x, y, inner, paperH);
        // The real text box sits under the paper, out of sight: it only listens to the keyboard
        _box.X = x;
        _box.Y = y;
        _box.Width = inner;
        _box.Height = paperH;

        // Each button is as wide as its words need (they differ a lot between languages); the spare room is shared out
        int by = _paper.Bottom + 8 + line + 12, gap = 10, bx = x;
        float wanted = 0f;
        var sizes = new Vector2[3];
        for (int i = 0; i < 3; i++)
        {
            sizes[i] = Game1.smallFont.MeasureString(_labels[i]);
            wanted += sizes[i].X + 28f;
        }
        int spare = Math.Max(0, (int)(inner - gap * 2 - wanted) / 3);
        for (int i = 0; i < 3; i++)
        {
            int bw = i == 2 ? x + inner - bx : (int)sizes[i].X + 28 + spare;
            _buttons[i] = new Rectangle(bx, by, bw, 48);
            _labelPos[i] = new Vector2((float)Math.Round(bx + (bw - sizes[i].X) / 2f), (float)Math.Round(by + (48 - sizes[i].Y) / 2f));
            bx += bw + gap;
        }

        allClickableComponents = new List<ClickableComponent>();
        for (int i = 0; i < 3; i++)
        {
            allClickableComponents.Add(new ClickableComponent(_buttons[i], "note" + i)
            {
                myID = 7600 + i,
                leftNeighborID = i > 0 ? 7600 + i - 1 : -1,
                rightNeighborID = i < 2 ? 7600 + i + 1 : -1
            });
        }
        if (Game1.options.SnappyMenus)
        {
            currentlySnappedComponent = allClickableComponents[0];
            snapCursorToCurrentSnappedComponent();
        }
        _lastText = null;
        Refresh();
    }

    /// <summary>Only when the text changes: wrapping, counter and the place of the caret.</summary>
    private void Refresh()
    {
        string text = _box.Text ?? string.Empty;
        if (ReferenceEquals(text, _lastText))
            return;
        // Typed or pasted: the marks that cannot travel never reach the paper
        string kept = StripLive(text);
        if (!string.Equals(kept, text, StringComparison.Ordinal))
        {
            _box.Text = kept;
            text = _box.Text ?? string.Empty;
        }
        _lastText = text;
        _showRefused = false;
        _wrapped = Game1.parseText(text, Game1.smallFont, _paper.Width - 28);
        _count = text.Length + "/" + TravelNoteFilter.MaxLength;
        int lastBreak = _wrapped.LastIndexOf('\n');
        string lastLine = lastBreak < 0 ? _wrapped : _wrapped.Substring(lastBreak + 1);
        int lines = 1;
        foreach (char c in _wrapped)
        {
            if (c == '\n')
                lines++;
        }
        _caret = new Vector2(_paper.X + 14 + Game1.smallFont.MeasureString(lastLine).X + 2, _paper.Y + 14 + (lines - 1) * Game1.smallFont.LineSpacing);
    }

    /// <summary>Like <see cref="TravelNoteFilter.Clean"/>, but a space at the end stays while the farmer is still typing.</summary>
    private static string StripLive(string text)
    {
        string cleaned = TravelNoteFilter.Clean(text + "|");
        // The trailing bar is not an allowed mark, so Clean drops it and only trims a space that was really the last key
        return text.EndsWith(' ') && cleaned.Length > 0 && cleaned.Length < TravelNoteFilter.MaxLength && !cleaned.EndsWith(' ') ? cleaned + " " : cleaned;
    }

    private void Finish(bool keep)
    {
        if (_done)
            return;
        string note = keep ? TravelNoteFilter.Clean(_box.Text) : string.Empty;
        if (note.Length > 0 && !TravelNoteFilter.IsAcceptable(note))
        {
            _showRefused = true;
            Game1.playSound("cancel");
            return;
        }
        Close(note);
    }

    private void Close(string? result)
    {
        if (_done)
            return;
        _done = true;
        ReleaseKeyboard();
        Game1.playSound(result == null ? "bigDeSelect" : "smallSelect");
        exitThisMenuNoSound();
        _onDone(result);
    }

    private void ReleaseKeyboard()
    {
        _box.Selected = false;
        if (ReferenceEquals(Game1.keyboardDispatcher.Subscriber, _box))
            Game1.keyboardDispatcher.Subscriber = null;
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
            Close(null);
        else if (_paper.Contains(x, y))
        {
            _box.SelectMe();
            Game1.keyboardDispatcher.Subscriber = _box;
        }
        else if (_buttons[0].Contains(x, y))
            Finish(keep: true);
        else if (_buttons[1].Contains(x, y))
            Finish(keep: false);
        else if (_buttons[2].Contains(x, y))
            Close(null);
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape)
            Close(null);
        else if (!_box.Selected)
            base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.B)
            Close(null);
        else
            base.receiveGamePadButton(b);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        _blink += time.ElapsedGameTime.TotalMilliseconds;
        Refresh();
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.6f);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, width, height, new Color(252, 242, 218));
        int x = xPositionOnScreen + 28;
        int y = yPositionOnScreen + 24;
        b.DrawString(Game1.dialogueFont, _title, new Vector2(x, y), new Color(76, 38, 16));
        b.DrawString(Game1.smallFont, _hintWrapped, new Vector2(x, y + Game1.dialogueFont.LineSpacing + 10), new Color(104, 72, 40));

        // The paper: cream sheet with ruled lines, like the letters of the game
        b.Draw(Game1.staminaRect, new Rectangle(_paper.X + 4, _paper.Y + 4, _paper.Width, _paper.Height), Color.Black * 0.18f);
        b.Draw(Game1.staminaRect, _paper, new Color(255, 250, 232));
        int line = Game1.smallFont.LineSpacing;
        for (int i = 1; i <= 5; i++)
            b.Draw(Game1.staminaRect, new Rectangle(_paper.X + 10, _paper.Y + 12 + i * line, _paper.Width - 20, 1), new Color(196, 170, 130) * 0.7f);
        b.Draw(Game1.staminaRect, new Rectangle(_paper.X, _paper.Y, _paper.Width, 2), new Color(182, 146, 100));
        b.Draw(Game1.staminaRect, new Rectangle(_paper.X, _paper.Bottom - 2, _paper.Width, 2), new Color(182, 146, 100));
        b.DrawString(Game1.smallFont, _wrapped, new Vector2(_paper.X + 14, _paper.Y + 14), new Color(52, 36, 96));
        if (_box.Selected && (int)(_blink / 500) % 2 == 0)
            b.Draw(Game1.staminaRect, new Rectangle((int)_caret.X, (int)_caret.Y + 2, 2, line - 6), new Color(52, 36, 96));

        int under = _paper.Bottom + 8;
        if (_showRefused)
            b.DrawString(Game1.smallFont, _refused, new Vector2(x, under), new Color(170, 40, 30));
        Vector2 countSize = Game1.smallFont.MeasureString(_count);
        b.DrawString(Game1.smallFont, _count, new Vector2(_paper.Right - countSize.X, under), new Color(104, 72, 40));

        int mx = Game1.getMouseX(true), my = Game1.getMouseY(true);
        for (int i = 0; i < 3; i++)
        {
            Color tint = i == 0 ? new Color(204, 238, 194) : i == 1 ? new Color(246, 230, 190) : new Color(238, 214, 196);
            if (_buttons[i].Contains(mx, my))
                tint = Color.Lerp(tint, Color.White, 0.35f);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), _buttons[i].X, _buttons[i].Y, _buttons[i].Width, _buttons[i].Height, tint, 1f, drawShadow: false);
            b.DrawString(Game1.smallFont, _labels[i], _labelPos[i], new Color(64, 30, 12));
        }
        upperRightCloseButton?.draw(b);
        drawMouse(b);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        Layout();
    }

    protected override void cleanupBeforeExit()
    {
        ReleaseKeyboard();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        ReleaseKeyboard();
        base.emergencyShutDown();
    }
}
