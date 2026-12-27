using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace ValleyBuddies.Utilities;

/// <summary>
/// The game's own question box, with its answers in two columns. The game stacks every answer in a single column and lets
/// the top of a long list run off a low window (720p, a Steam Deck, a larger interface scale). This box takes its place
/// only when that would happen to a question of this mod; everywhere else the original one stays.
/// </summary>
internal sealed class TwoColumnQuestionBox : DialogueBox
{
    /// <summary>The largest letters that let every answer fit win.</summary>
    private enum Letters { Large, Medium, Small }

    private const int Inset = 8;            // from the edge of the box to the cells, and from a cell to its text
    private const int ColumnGap = 16;
    private const int RowGap = 16;
    private const int SideMargin = 40;      // the wooden frame is drawn outside the box
    private const int TopMargin = 28;

    private readonly List<Rectangle> _cells = new();
    private readonly List<string> _texts = new();
    private readonly Response[] _answers;
    private int _x, _y;
    private Letters _letters;
    private string _question = string.Empty;

    private TwoColumnQuestionBox(string question, Response[] answers)
        : base(question, answers, WidthFor())
    {
        _answers = answers;
        Arrange();
    }

    /// <summary>Swaps a question of this mod that does not fit the window for one that does.</summary>
    internal static void FitIfTooTall(IClickableMenu? menu)
    {
        if (!DevicePieces.HasSameQuestions || menu is not DialogueBox box || box.GetType() != typeof(DialogueBox) || !box.isQuestion || box.characterDialogue != null)
            return;
        if (DevicePieces.AnswersOf(box) is not { Length: > 3 } answers || (DevicePieces.HeightOf(box) + 64 <= Game1.uiViewport.Height && box.width <= Game1.uiViewport.Width))
            return;
        if (Game1.currentLocation?.afterQuestion?.Method.DeclaringType?.Assembly != typeof(TwoColumnQuestionBox).Assembly)
            return;                         // somebody else's question
        if (ReferenceEquals(Game1.activeClickableMenu, box))
            Game1.activeClickableMenu = new TwoColumnQuestionBox(DevicePieces.WordsOf(box), answers);
    }

    private static int WidthFor() => Math.Min(1200, Game1.uiViewport.Width - SideMargin * 2);

    private int Rows => (_answers.Length + 1) / 2;

    private SpriteFont Font => _letters == Letters.Medium ? Game1.dialogueFont : Game1.smallFont;

    // ------------------------------------------------------------------ layout
    private void Arrange()
    {
        width = WidthFor();
        int room = Game1.uiViewport.Height - TopMargin * 2;
        for (_letters = Letters.Large; ; _letters++)
        {
            height = Measure();
            if (height <= room || _letters == Letters.Small)
                break;
        }

        _x = (Game1.uiViewport.Width - width) / 2;
        _y = Math.Max(TopMargin, Math.Min(Game1.uiViewport.Height - height - 64, Game1.uiViewport.Height - TopMargin - height));
        xPositionOnScreen = _x;
        yPositionOnScreen = _y;
        DevicePieces.Place(this, _x, _y, height);
        for (int i = 0; i < _cells.Count; i++)
            _cells[i] = new Rectangle(_cells[i].X + _x, _cells[i].Y + _y, _cells[i].Width, _cells[i].Height);
        if (DevicePieces.ShowsAnswers(this))
            ShowAnswers();
    }

    /// <summary>Lays the cells out from (0, 0) and returns the height the whole box needs.</summary>
    private int Measure()
    {
        bool large = _letters == Letters.Large;
        int column = (width - Inset * 2 - ColumnGap) / 2;
        _question = large ? DevicePieces.WordsOf(this) : Game1.parseText(DevicePieces.WordsOf(this), Game1.dialogueFont, width - Inset * 4);
        int top = Inset + 4 + (large
            ? SpriteText.getHeightOfString(_question, width - Inset * 2) + 28
            : (int)Game1.dialogueFont.MeasureString(_question).Y + 8);

        _cells.Clear();
        _texts.Clear();
        var heights = new int[_answers.Length];
        for (int i = 0; i < _answers.Length; i++)
        {
            string text = _answers[i].responseText;
            if (!large)
                text = Game1.parseText(text, Font, column - Inset * 2);
            _texts.Add(text);
            heights[i] = large ? SpriteText.getHeightOfString(text, column - Inset * 2) : (int)Font.MeasureString(text).Y;
        }

        int gap = large ? RowGap : RowGap - 4;
        for (int i = 0; i < _answers.Length; i++)
        {
            int row = i % Rows, cellTop = top;
            for (int r = 0; r < row; r++)
                cellTop += RowHeight(r) + gap;
            _cells.Add(new Rectangle(Inset + i / Rows * (column + ColumnGap), cellTop, column, RowHeight(row) + gap));
        }

        return _cells[Rows - 1].Bottom + Inset;

        int RowHeight(int row) => Math.Max(heights[row], row + Rows < heights.Length ? heights[row + Rows] : 0);
    }

    /// <summary>The cells as the game knows them: up and down walk the whole list, left and right change column.</summary>
    private void ShowAnswers()
    {
        var cells = new List<ClickableComponent>();
        for (int i = 0; i < _cells.Count; i++)
        {
            bool right = i >= Rows;
            cells.Add(new ClickableComponent(_cells[i], string.Empty)
            {
                myID = i,
                upNeighborID = i > 0 ? i - 1 : -1,
                downNeighborID = i < _cells.Count - 1 ? i + 1 : -1,
                leftNeighborID = right ? i - Rows : -1,
                rightNeighborID = right ? -1 : Math.Min(i + Rows, _cells.Count - 1)
            });
        }
        DevicePieces.CellsOf(this, cells);
        populateClickableComponentList();
        if (Game1.options.gamepadControls)
        {
            snapToDefaultClickableComponent();
            DevicePieces.SelectedOf(this, currentlySnappedComponent?.myID ?? -1);
        }
    }

    // ------------------------------------------------------------------ the parts that depend on where an answer is
    public override void update(GameTime time)
    {
        if (!DevicePieces.IsMoving(this) && !DevicePieces.ShowsAnswers(this))
        {
            DevicePieces.ShowsAnswers(this, true);          // the game would build its single column now
            ShowAnswers();
        }
        base.update(time);
    }

    public override void performHoverAction(int mouseX, int mouseY)
    {
        if (DevicePieces.IsMoving(this) || DevicePieces.CellsOf(this) is not { } cells)
            return;

        int before = DevicePieces.SelectedOf(this), now = Game1.options.gamepadControls && currentlySnappedComponent != null ? currentlySnappedComponent.myID : -1;
        for (int i = 0; i < cells.Count; i++)
        {
            if (!cells[i].containsPoint(mouseX, mouseY))
                continue;
            now = i;
            currentlySnappedComponent = cells[i];
            break;
        }
        if (now != before)
            Game1.playSound("Cowboy_gunshot");
        if (Game1.options.SnappyMenus && currentlySnappedComponent != null)
            now = currentlySnappedComponent.myID;
        DevicePieces.SelectedOf(this, now);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Arrange();

    public override void draw(SpriteBatch b)
    {
        if (DevicePieces.IsMoving(this) || width < 16 || height < 16)
        {
            base.draw(b);
            return;
        }

        DevicePieces.DrawWood(this, b, new Rectangle(_x, _y, width, height));
        if (_y >= 92)
        {
            // the little sign the game puts over its own questions
            b.Draw(Game1.mouseCursors_1_6, new Vector2(_x + width - 72, _y - 88), new Rectangle(495, 461, 17, 19), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.87f);
            b.Draw(Game1.mouseCursors_1_6, new Vector2(_x + width - 52, _y - 72), new Rectangle(470 + (int)Game1.currentGameTime.TotalGameTime.TotalMilliseconds % 900 / 150 * 7, 447, 7, 12), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.88f);
        }

        if (_letters == Letters.Large)
            SpriteText.drawString(b, _question, _x + Inset, _y + Inset + 4, 999999, width - Inset * 2);
        else
            Utility.drawTextWithShadow(b, _question, Game1.dialogueFont, new Vector2(_x + Inset * 2, _y + Inset + 4), Game1.textColor);

        int selected = DevicePieces.SelectedOf(this);
        for (int i = 0; i < _cells.Count; i++)
        {
            Rectangle cell = _cells[i];
            bool chosen = i == selected;
            if (chosen)
                drawTextureBox(b, Game1.mouseCursors, new Rectangle(375, 357, 3, 3), cell.X, cell.Y, cell.Width, cell.Height, Color.White, 4f, drawShadow: false);
            if (_letters == Letters.Large)
                SpriteText.drawString(b, _texts[i], cell.X + Inset, cell.Y + RowGap / 2, 999999, cell.Width - Inset * 2, 999999, chosen ? 1f : 0.6f);
            else
                Utility.drawTextWithShadow(b, _texts[i], Font, new Vector2(cell.X + Inset, cell.Y + 6), Game1.textColor * (chosen ? 1f : 0.75f));
        }
        drawMouse(b);
    }
}
