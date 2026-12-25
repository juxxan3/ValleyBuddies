using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Tools;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The drawer of the table, with five things in it: the bowl where dyes are mixed, ninety cloths, the stamps, the things of
/// your bag (to borrow their colors) and the book of designs. Whatever is pointed at is seen at once on the piece; nothing
/// is done until it is pressed.
/// </summary>
internal sealed partial class WorkTable
{
    internal enum Page { Mix, Cloths, Stamps, Things, Book }

    private const int CellsPerLeaf = 18;

    /// <summary>The first leaves of the book are not designs: keep this one, copy it as text, lay one from text.</summary>
    private const int Keep = 0, Copy = 1, Paste = 2, FirstDesign = 3;

    private Page _page = Page.Mix;
    private readonly int[] _leaf = new int[5];
    private readonly List<(Item Item, ItemDyes.Palette Palette)> _bag = new();
    private List<DesignBook.Leaf> _designs = new();
    private readonly Dictionary<int, Texture2D> _pictures = new();
    private int _tearing = -1;

    private int CountOf(Page page) => page switch
    {
        Page.Cloths => CraftBank.PatternCount + 1,
        Page.Stamps => CraftBank.Stamps.Length,
        Page.Things => _bag.Count,
        Page.Book => FirstDesign + _designs.Count,
        _ => 0,
    };

    private int LeavesOf(Page page) => Math.Max(1, (CountOf(page) + CellsPerLeaf - 1) / CellsPerLeaf);

    /// <summary>What is in a cell of the open page, or -1.</summary>
    private int IndexOf(int cell) => _page != Page.Mix && _leaf[(int)_page] * CellsPerLeaf + cell is var index && index < CountOf(_page) ? index : -1;

    private void TellDrawer(List<int> things)
    {
        if (_page == Page.Mix)
        {
            things.Add(Field);
            things.Add(Ribbon);
            for (int i = 0; i < Chips; i++)
                things.Add(Chip + i);
            return;
        }
        for (int i = 0; i < CellsPerLeaf; i++)
        {
            if (IndexOf(i) >= 0)
                things.Add(Cell + i);
        }
        if (LeavesOf(_page) > 1)
        {
            things.Add(PageBefore);
            things.Add(PageAfter);
        }
    }

    /// <summary>The things of the bag that have a color to lend, each kind once. Tools are left in peace.</summary>
    private void ReadThings()
    {
        _bag.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Item? item in Game1.player.Items)
        {
            if (item == null || item is StardewValley.Tool and not MeleeWeapon || !seen.Add(item.QualifiedItemId))
                continue;
            if (ItemDyes.Of(item) is { } palette)
                _bag.Add((item, palette));
        }
        _leaf[(int)Page.Things] = Math.Min(_leaf[(int)Page.Things], LeavesOf(Page.Things) - 1);
    }

    private void ReadBook()
    {
        foreach (Texture2D picture in _pictures.Values)
            picture.Dispose();
        _pictures.Clear();
        _tearing = -1;
        _designs = DesignBook.Of(_trade);
        _leaf[(int)Page.Book] = Math.Min(_leaf[(int)Page.Book], LeavesOf(Page.Book) - 1);
    }

    private void TurnTo(Page page)
    {
        if (page == _page)
            return;
        _page = page;
        if (page == Page.Things)
            ReadThings();
        else if (page == Page.Book)
            ReadBook();
        Peek(Nothing);
        Connect();
        Game1.playSound("shwip");
    }

    private void Leaf(int step)
    {
        int leaves = LeavesOf(_page);
        if (_page == Page.Mix || leaves < 2)
            return;
        ref int leaf = ref _leaf[(int)_page];
        leaf = (leaf + step + leaves) % leaves;
        _tearing = -1;
        Connect();
        Peek(Over);
        Game1.playSound("shwip");
    }

    // ------------------------------------------------------------------ seeing before doing
    /// <summary>The piece as it would be with what is pointed at. Only on paper.</summary>
    private void Peek(int over)
    {
        CraftDesign? peek = null;
        int index = over is >= Cell and < Cell + CellsPerLeaf ? IndexOf(over - Cell) : -1;
        if (over - Cell != _tearing)
            _tearing = -1;
        if (over is >= Chip and < Chip + Chips && _page == Page.Mix)
        {
            peek = _board.Design.Clone();
            peek.Dyes[_dye] = MixingBowl.Drop(peek.Dyes[_dye], over - Chip);
        }
        else if (_page == Page.Cloths && index > 0)
        {
            peek = _board.Design.Clone();
            PaintBoard.Cover(peek, _board.Mold, index - 1, _dye, _second, _third);
        }
        else if (_page == Page.Things && index >= 0)
        {
            peek = _board.Design.Clone();
            Array.Copy(ItemDyes.Dress(peek, _bag[index].Palette), peek.Dyes, peek.Dyes.Length);
        }
        else if (_page == Page.Book && index >= FirstDesign)
        {
            peek = _designs[index - FirstDesign].Design.Clone();
            peek.SetMold(MoldFor(peek));
        }

        if (peek == null && _peek == null)
            return;
        _peek = peek;
        Refresh();
    }

    /// <summary>The cut of a design, if it is open for this player; if not, the one on the table.</summary>
    private int MoldFor(CraftDesign design) => design.Mold % _cuts < _open ? design.Mold : _board.Design.Mold;

    // ------------------------------------------------------------------ doing
    private void DoCell(int cell)
    {
        int index = IndexOf(cell);
        if (index < 0)
            return;
        switch (_page)
        {
            case Page.Cloths when index == 0:
                Surprise();
                return;
            case Page.Cloths:
                _board.Cover(index - 1, _dye, _second, _third);
                Game1.playSound("slosh");
                Twinkle();
                break;
            case Page.Stamps:
                (_stamp, _quarters) = (index, 0);
                Take(Tool.Stamp);
                Game1.playSound("smallSelect");
                return;
            case Page.Things:
                bool isNew = _board.Soak(ItemDyes.Dress(_board.Design, _bag[index].Palette));
                _bowl.Take(_board.Design.Dyes[_dye]);
                Sing(isNew, "bubbles");
                if (isNew)
                    Twinkle();
                break;
            case Page.Book when index == Keep:
                KeepSketch();
                return;
            case Page.Book when index == Copy:
                CopyText();
                return;
            case Page.Book when index == Paste:
                PasteText();
                return;
            case Page.Book:
                CraftDesign design = _designs[index - FirstDesign].Design;
                _board.Lay(design, MoldFor(design));
                Landed();
                break;
        }
        _peek = null;
        Refresh();
    }

    /// <summary>The other thing a cell can do, with the right button.</summary>
    private void DoOther(int cell)
    {
        int index = IndexOf(cell);
        if (index < 0)
            return;
        switch (_page)
        {
            case Page.Cloths:
                // the three dyes change places
                (_dye, _second, _third) = (_second, _third, _dye);
                _bowl.Take(_board.Design.Dyes[_dye]);
                Game1.playSound("shwip");
                Peek(Cell + cell);
                return;
            case Page.Things:
                // only the pot in the hand, with the color that thing is remembered by
                _peek = null;
                _board.Begin();
                _board.Mix(_dye, _bag[index].Palette.Main);
                Sing(_board.End(), "bubbles");
                _bowl.Take(_board.Design.Dyes[_dye]);
                Refresh();
                return;
            case Page.Book when index >= FirstDesign:
                TearOut(cell, _designs[index - FirstDesign]);
                return;
        }
    }

    /// <summary>Any cloth, in three dyes that are not the same.</summary>
    private void Surprise()
    {
        _dye = (byte)Game1.random.Next(1, CraftDesign.DyeCount);
        do
            _second = (byte)Game1.random.Next(1, CraftDesign.DyeCount);
        while (_second == _dye);
        do
            _third = (byte)Game1.random.Next(1, CraftDesign.DyeCount);
        while (_third == _dye || _third == _second);
        _bowl.Take(_board.Design.Dyes[_dye]);
        _board.Cover(Game1.random.Next(CraftBank.PatternCount), _dye, _second, _third);
        Game1.playSound("discoverMineral");
        Twinkle();
    }

    /// <summary>A few sparks around the piece.</summary>
    private void Twinkle()
    {
        Rectangle box = BoxOf(Cloth);
        Burst(new Vector2(box.Center.X, box.Center.Y), CloudBit.Sparkle, 10, 40f, null, 620);
    }

    private void Landed()
    {
        _sheet = Cut0;
        _bowl.Take(_board.Design.Dyes[_dye]);
        Game1.playSound("shwip");
        Twinkle();
    }

    // ------------------------------------------------------------------ the book of designs
    private void KeepSketch()
    {
        if (!_board.IsPainted || !DesignBook.Keep(_trade, _board.Design))
        {
            Game1.playSound("cancel");
            Notice(I18n.Get(_board.IsPainted ? "table.book.known" : "table.book.blank"));
            return;
        }
        ReadBook();
        Connect();
        Game1.playSound("newArtifact");
        Notice(I18n.Get("table.book.kept"));
        Rectangle box = BoxOf(Cell + FirstDesign);
        Burst(new Vector2(box.Center.X, box.Center.Y), CloudBit.Star, 8, 14f, null, 700);
    }

    /// <summary>A sketch is torn out at the second press, so that none is lost by mistake.</summary>
    private void TearOut(int cell, DesignBook.Leaf leaf)
    {
        if (leaf.Kept < 0)
        {
            Game1.playSound("cancel");
            Notice(I18n.Get("table.book.made"));
            return;
        }
        if (_tearing != cell)
        {
            _tearing = cell;
            Game1.playSound("smallSelect");
            Notice(I18n.Get("table.book.tear"));
            return;
        }
        DesignBook.TearOut(_trade, leaf.Kept);
        _peek = null;
        ReadBook();
        Connect();
        Refresh();
        Game1.playSound("scissors");
        Notice(I18n.Get("table.book.torn"));
    }

    private void CopyText()
    {
        bool isDone = false;
        try
        {
            isDone = SetClipboard(DesignBook.ToText(_trade, _board.Design));
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Crafts] The design could not be copied: {ex.Message}", LogLevel.Trace);
        }
        Sing(isDone, "smallSelect");
        Notice(I18n.Get(isDone ? "table.book.copied" : "table.book.no_clipboard"));
    }

    private void PasteText()
    {
        string text = string.Empty;
        try
        {
            text = GetClipboard();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Crafts] The design could not be pasted: {ex.Message}", LogLevel.Trace);
        }
        if (DesignBook.FromText(_trade, text, out ICraftTrade? other) is not { } design)
        {
            Game1.playSound("cancel");
            Notice(other != null ? I18n.Get("table.book.other", new { trade = I18n.Get($"crafts.{other.Key}.trade") }) : I18n.Get("table.book.no_code"));
            return;
        }
        _peek = null;
        _board.Lay(design, MoldFor(design));
        Landed();
        Refresh();
        Notice(I18n.Get("table.book.pasted"));
    }

    // looked for by its name: a phone may not have this piece of the game, and a mod that mentions a piece that is not there is not loaded at all
    private static Type? Clipboard => typeof(Game1).Assembly.GetType("StardewValley.DesktopClipboard");

    private static bool SetClipboard(string text) =>
        Clipboard?.GetMethod("SetText", new[] { typeof(string) })?.Invoke(null, new object[] { text }) is true;

    private static string GetClipboard()
    {
        object?[] text = { string.Empty };
        Clipboard?.GetMethod("GetText", new[] { typeof(string).MakeByRefType() })?.Invoke(null, text);
        return text[0] as string ?? string.Empty;
    }

    // ------------------------------------------------------------------ mixing
    private void Blend(int x, int y)
    {
        Rectangle box = BoxOf(_mixing);
        float u = (x - box.X) / (float)box.Width, v = (y - box.Y) / (float)box.Height;
        if (_mixing == Field)
        {
            _bowl.PickTone(u, 1f - v);
        }
        else
        {
            _bowl.PickHue(u);
            // a gray would not notice
            if (_bowl.Strength < 0.12f || _bowl.Light < 0.12f)
                _bowl.PickTone(Math.Max(_bowl.Strength, 0.55f), Math.Max(_bowl.Light, 0.75f));
        }
        _board.Mix(_dye, _bowl.Now);
    }

    // ------------------------------------------------------------------ how it is drawn
    private static readonly Color Paperish = new(250, 236, 204), Pressed = new(255, 249, 226), Wood = new(74, 38, 30), Gold = new(255, 206, 92);

    private Texture2D? _cloths, _stamps;
    private (Color, Color, Color) _clothsOf;

    private void DrawDrawer(SpriteBatch b, Texture2D bits)
    {
        for (int i = 0; i < 5; i++)
        {
            Rectangle box = BoxOf(Tab + i);
            bool isOpen = i == (int)_page;
            int up = (int)MathF.Round((isOpen ? 2f : 1.2f * SwellOf(Tab + i)) * Px);
            b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y - up, box.Width, box.Height + up), Wood);
            b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y - up + Px, box.Width - 2 * Px, box.Height + up - Px), isOpen ? Pressed : Color.Lerp(new Color(206, 168, 120), Paperish, 0.5f * SwellOf(Tab + i)));
            DrawPiece(b, bits, TabPiece(i), new Vector2(box.Center.X, box.Center.Y - up + Px * 0.5f), Px * 0.86f, 0f, 0f, SpriteEffects.None, isOpen ? 1f : 0.86f);
        }

        if (_page == Page.Mix)
        {
            DrawBowl(b, bits);
            return;
        }
        if (_page == Page.Cloths)
            WeaveCloths();
        for (int i = 0; i < CellsPerLeaf; i++)
        {
            int index = IndexOf(i);
            if (index >= 0)
                DrawCell(b, bits, i, index);
        }
        if (_page == Page.Things && _bag.Count == 0)
            Words(_noThings, 84).Draw(b, Spot(269f, 107f), new Color(136, 88, 56));

        int leaves = LeavesOf(_page);
        if (leaves < 2)
            return;
        DrawArrow(b, bits, PageBefore, isBack: true);
        DrawArrow(b, bits, PageAfter, isBack: false);
        float gap = Math.Min(8f, 60f / leaves);
        for (int i = 0; i < leaves; i++)
        {
            bool isHere = i == _leaf[(int)_page];
            Vector2 at = Spot(269f + (i - (leaves - 1) / 2f) * gap, 135.5f);
            int side = isHere ? 4 * Px : 2 * Px;
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - side / 2, (int)at.Y - side / 2, side, side), isHere ? new Color(190, 52, 52) : new Color(168, 128, 92));
        }
    }

    private void DrawArrow(SpriteBatch b, Texture2D bits, int id, bool isBack)
    {
        Rectangle box = BoxOf(id);
        DrawPiece(b, bits, isBack ? BeforePiece : AfterPiece, new Vector2(box.Center.X, box.Center.Y), Px * (1f + 0.18f * SwellOf(id)));
    }

    private void DrawCell(SpriteBatch b, Texture2D bits, int cell, int index)
    {
        Rectangle box = BoxOf(Cell + cell);
        float swell = SwellOf(Cell + cell);
        var middle = new Vector2(box.Center.X, box.Center.Y);
        int side = 13 * Px + (int)MathF.Round(swell * 1.5f) * Px, shake = _tearing == cell ? (int)(MathF.Sin((float)Age * 0.05f) * Px * 0.6f) : 0;
        var frame = new Rectangle((int)middle.X - side / 2 + shake, (int)middle.Y - side / 2, side, side);
        bool isButton = _page == Page.Cloths && index == 0 || _page == Page.Book && index < FirstDesign;
        if (isButton)
        {
            Rectangle piece = _page == Page.Cloths ? DicePiece : index switch { Keep => KeepPiece, Copy => CopyPiece, _ => PastePiece };
            DrawPiece(b, bits, piece, middle, Px * (0.86f + 0.16f * swell), swell * Px, _page == Page.Cloths ? swell * MathF.Sin((float)Age * 0.012f) * 0.25f : 0f);
            return;
        }

        bool isChosen = _page == Page.Stamps && _tool == Tool.Stamp && index == _stamp;
        b.Draw(Game1.staminaRect, new Rectangle(frame.X + Px / 2, frame.Y + Px, frame.Width, frame.Height), Color.Black * 0.22f);
        b.Draw(Game1.staminaRect, new Rectangle(frame.X - Px / 2, frame.Y - Px / 2, frame.Width + Px, frame.Height + Px), swell > 0.3f || isChosen ? Gold : new Color(150, 104, 70));
        b.Draw(Game1.staminaRect, frame, _page == Page.Stamps ? isChosen ? new Color(255, 236, 170) : Pressed : new Color(226, 200, 156));
        switch (_page)
        {
            case Page.Cloths:
                b.Draw(_cloths!, frame, new Rectangle((index - 1) * ClothSide, 0, ClothSide, ClothSide), Color.White);
                break;
            case Page.Stamps:
                CraftBank.Stamp stamp = CraftBank.Stamps[index];
                int dot = Math.Max(1, (side - Px) / 7);
                Color ink = isChosen || swell > 0.3f ? _board.Design.Dyes[_dye] : new Color(92, 56, 48);
                b.Draw(StampSheet, new Rectangle((int)middle.X - stamp.Width * dot / 2, (int)middle.Y - stamp.Height * dot / 2, stamp.Width * dot, stamp.Height * dot), new Rectangle(index * 7, 0, stamp.Width, stamp.Height), ink);
                break;
            case Page.Things:
                float size = MathF.Max(0.5f, Px * 0.19f) * (1f + 0.12f * swell);
                _bag[index].Item.drawInMenu(b, middle - new Vector2(32f, 32f), size, 1f, 0.9f, StackDrawType.Hide, Color.White, drawShadow: false);
                break;
            case Page.Book:
                DesignBook.Leaf leaf = _designs[index - FirstDesign];
                Texture2D picture = PictureOf(index - FirstDesign);
                float fit = side * 0.92f / Math.Max(picture.Width, picture.Height), whole = MathF.Floor(fit);
                fit = whole >= 1f && whole > fit * 0.7f ? whole : fit;
                b.Draw(picture, middle + new Vector2(shake, 0f), null, Color.White, 0f, new Vector2(picture.Width / 2f, picture.Height / 2f), fit, SpriteEffects.None, 1f);
                if (leaf.Kept >= 0)
                    CloudBits.Draw(b, CloudBit.Star, new Vector2(frame.Right - Px, frame.Y + Px), Color.White, Math.Max(1f, Px * 0.4f));
                break;
        }
    }

    /// <summary>A design as a small picture: only its cloth and its paint.</summary>
    private Texture2D PictureOf(int design)
    {
        if (_pictures.TryGetValue(design, out Texture2D? picture))
            return picture;
        return _pictures[design] = Portray(_trade, _designs[design].Design);
    }

    internal static Texture2D Portray(ICraftTrade trade, CraftDesign design)
    {
        Color[] mold = trade.GetMold(design.Mold), pixels = new Color[mold.Length];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = mold[i].A == 0 ? Color.Transparent : design.Cells[i] == 0 ? mold[i] : CraftPaint.Shade(design.Dyes[design.Cells[i]], mold[i]);
        return CraftRegistry.ToTexture(pixels, trade.Width, trade.Height);
    }

    private const int ClothSide = 13;

    /// <summary>Every cloth of the bank in the three dyes of the moment.</summary>
    private void WeaveCloths()
    {
        CraftDesign design = _board.Design;
        var dyes = (design.Dyes[_dye], design.Dyes[_second], design.Dyes[_third]);
        if (_cloths != null && dyes == _clothsOf)
            return;
        _clothsOf = dyes;
        const int count = CraftBank.PatternCount, wide = count * ClothSide;
        var pixels = new Color[wide * ClothSide];
        for (int cloth = 0; cloth < count; cloth++)
        {
            for (int i = 0; i < ClothSide * ClothSide; i++)
                pixels[i / ClothSide * wide + cloth * ClothSide + i % ClothSide] = CraftBank.Pattern(cloth, i % ClothSide, i / ClothSide, ClothSide, ClothSide) switch { 0 => dyes.Item1, 1 => dyes.Item2, _ => dyes.Item3 };
        }
        _cloths ??= new Texture2D(Game1.graphics.GraphicsDevice, wide, ClothSide);
        _cloths.SetData(pixels);
    }

    private Texture2D StampSheet
    {
        get
        {
            if (_stamps == null)
            {
                int wide = CraftBank.Stamps.Length * 7;
                var pixels = new Color[wide * 7];
                for (int s = 0; s < CraftBank.Stamps.Length; s++)
                {
                    CraftBank.Stamp stamp = CraftBank.Stamps[s];
                    for (int i = 0; i < stamp.Cells.Length; i++)
                    {
                        if (stamp.Cells[i])
                            pixels[i / stamp.Width * wide + s * 7 + i % stamp.Width] = Color.White;
                    }
                }
                _stamps = CraftRegistry.ToTexture(pixels, wide, 7);
            }
            return _stamps;
        }
    }

    private void DrawBowl(SpriteBatch b, Texture2D bits)
    {
        Rectangle field = BoxOf(Field), ribbon = BoxOf(Ribbon);
        ribbon = new Rectangle(ribbon.X, ribbon.Y + 2 * Px, ribbon.Width, ribbon.Height - 4 * Px);
        Framed(field);
        b.Draw(_bowl.Field, field, Color.White);
        Framed(ribbon);
        b.Draw(_bowl.Ribbon, ribbon, Color.White);

        // a ring over the tone, a slider over the hue
        var at = new Point(field.X + (int)(_bowl.Strength * (field.Width - 1)), field.Y + (int)((1f - _bowl.Light) * (field.Height - 1)));
        Ring(new Rectangle(at.X - 3 * Px, at.Y - 3 * Px, 6 * Px, 6 * Px), _bowl.Now);
        int along = ribbon.X + (int)(_bowl.Hue * ribbon.Width);
        Ring(new Rectangle(along - 2 * Px, ribbon.Y - 2 * Px, 4 * Px, ribbon.Height + 4 * Px), MixingBowl.Of(_bowl.Hue, 0.78f, 0.95f));

        // the pot in the hand, large, and the six drops under it
        DrawPot(b, bits, Spot(300f, 94f) + new Vector2(0f, MathF.Sin(_stir * 9f) * _stir * Px), Shown.Dyes[_dye], MathF.Max(1f, MathF.Round(Px * 1.3f)), 1f);
        for (int i = 0; i < Chips; i++)
        {
            Rectangle box = BoxOf(Chip + i);
            int grow = (int)MathF.Round(SwellOf(Chip + i)) * Px / 2;
            var drop = new Rectangle(box.X + Px - grow, box.Y + Px / 2 - grow, box.Width - 2 * Px + 2 * grow, box.Height - Px + 2 * grow);
            b.Draw(Game1.staminaRect, new Rectangle(drop.X - Px / 2, drop.Y - Px / 2, drop.Width + Px, drop.Height + Px), SwellOf(Chip + i) > 0.3f ? Gold : Wood);
            b.Draw(Game1.staminaRect, drop, MixingBowl.Drop(_board.Design.Dyes[_dye], i));
        }

        void Framed(Rectangle box) => b.Draw(Game1.staminaRect, new Rectangle(box.X - Px, box.Y - Px, box.Width + 2 * Px, box.Height + 2 * Px), Wood);

        void Ring(Rectangle box, Color inside)
        {
            int half = Math.Max(1, Px / 2);
            b.Draw(Game1.staminaRect, new Rectangle(box.X - half, box.Y - half, box.Width + 2 * half, box.Height + 2 * half), Wood);
            b.Draw(Game1.staminaRect, box, Color.White);
            b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + Px, box.Width - 2 * Px, box.Height - 2 * Px), inside);
        }
    }
}
