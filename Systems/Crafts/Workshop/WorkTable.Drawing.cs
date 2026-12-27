using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>How the table is drawn: its painting, the piece with the grain of what it is made of, and everything around it.</summary>
internal sealed partial class WorkTable
{
    internal const string BitsAsset = "assets/workshop/table_bits.png";

    // where the painter left each loose piece
    private static readonly Rectangle PlaquePiece = new(110, 52, 94, 20), QuillPiece = new(206, 52, 18, 20), LockPiece = new(226, 52, 12, 14), TagPiece = new(110, 76, 44, 22),
        DicePiece = new(0, 104, 14, 14), KeepPiece = new(16, 104, 14, 14), CopyPiece = new(32, 104, 14, 14), PastePiece = new(48, 104, 14, 14), WayPiece = new(64, 104, 14, 14),
        BeforePiece = new(84, 104, 9, 10), AfterPiece = new(96, 104, 9, 10), StampPiece = new(146, 36, 16, 12), ClosePiece = new(337, 494, 12, 12);

    /// <summary>Trousers and skirts laid out as in the bag, in the texture of their trade.</summary>
    internal static readonly Rectangle FoldedPiece = new(0, 672, 16, 16);

    private static readonly Color Chalk = new(255, 250, 232), Thread = new(255, 222, 120), InkBlue = new(66, 92, 150);

    private static Rectangle ToolPiece(int tool) => new(tool * 18, 0, 16, 16);

    private static Rectangle TabPiece(int tab) => new(110 + tab * 18, 36, 16, 12);

    /// <summary>What the dye of this trade comes in: spools, balls of yarn, pots of paint, icing, gems or glass.</summary>
    private int PotKind => _trade.Key switch { "shirt" or "pants" => 0, "hat" or "rug" or "toy" => 1, "boots" or "kite" => 2, "treat" => 3, "ring" => 4, _ => 5 };

    // ------------------------------------------------------------------ textures made here
    private const int Rim = 6;

    private Texture2D? _piece, _under, _over, _pattern, _patternMask;
    private Color[] _grain = Array.Empty<Color>();
    private int _grainOf = -1, _patternOf = -1, _makeOf;
    private float _makeSize;

    /// <summary>The finished texture of the piece. For clothes it is the one the game is dressing the doll with.</summary>
    private Texture2D Piece => _live.Texture ?? _piece!;

    private void Paint(CraftDesign design)
    {
        if (_live.HasBody)
            return;
        Color[] pixels = _trade.BuildPixels(design, out int w, out int h);
        if (_piece == null || _piece.Width != w || _piece.Height != h)
        {
            _piece?.Dispose();
            _piece = new Texture2D(Game1.graphics.GraphicsDevice, w, h);
        }
        _piece.SetData(pixels);
    }

    private void ForgetTextures()
    {
        foreach (Texture2D picture in _pictures.Values)
            picture.Dispose();
        _pictures.Clear();
        foreach (Texture2D? texture in new[] { _piece, _under, _over, _pattern, _patternMask, _cloths, _stamps, _shape, _flat })
            texture?.Dispose();
        _piece = _under = _over = _pattern = _patternMask = _cloths = _stamps = _shape = _flat = null;
    }

    /// <summary>
    /// What goes under and over the paint of one cut: its shadow on the table, its dark outline, its seam and the grain of
    /// what it is made of (threads, felt, leather, wool, metal, icing, fur, paper or glass), square by square.
    /// </summary>
    private void Weave(int number)
    {
        _grainOf = number;
        Color[] mold = _trade.GetMold(number);
        int w = _trade.Width, h = _trade.Height, s = _side, wide = w * s + 2 * Rim, tall = h * s + 2 * Rim;
        Color[] over = new Color[wide * tall], under = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                int i = y * wide + x;
                if (In(x, y))
                {
                    over[i] = Grain(x - Rim, y - Rim);
                    continue;
                }
                if (In(x - 1, y) || In(x + 1, y) || In(x, y - 1) || In(x, y + 1))
                    over[i] = new Color(38, 18, 30) * 0.86f;
                // two steps of shadow, to the right and down
                under[i] = Color.Black * (In(x - 2, y - 3) ? 0.34f : In(x - 3, y - 5) ? 0.16f : 0f);
            }
        }
        _over ??= new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        _under ??= new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        _over.SetData(over);
        _under.SetData(under);
        _grain = over;

        bool In(int x, int y)
        {
            x -= Rim;
            y -= Rim;
            return x >= 0 && y >= 0 && x < w * s && y < h * s && mold[y / s * w + x / s].A != 0;
        }

        // how far the edge of the piece is, up to four squares
        int Edge(int x, int y)
        {
            for (int d = 1; d <= 4; d++)
            {
                if (!In(x + Rim - d, y + Rim) || !In(x + Rim + d, y + Rim) || !In(x + Rim, y + Rim - d) || !In(x + Rim, y + Rim + d))
                    return d;
            }
            return 9;
        }

        Color Grain(int x, int y)
        {
            int u = x % s, v = y % s, cx = x / s, cy = y / s, dice = Hash(x, y) % 100;
            float light = 0f;                       // above zero it is lighter, under zero darker
            Color? own = null;
            switch (_trade.Key)
            {
                case "shirt" or "pants":
                    // threads that cross, a crease between squares and a seam all around
                    light = ((x + y) & 1) == 0 ? 0.045f : -0.035f;
                    light += (x & 3) == 1 ? -0.035f : (y & 3) == 2 ? 0.03f : 0f;
                    if (u == s - 1 || v == s - 1)
                        light -= 0.09f;
                    else if (u == 0 || v == 0)
                        light += 0.07f;
                    int edge = Edge(x, y);
                    if (edge == 1)
                        light -= 0.12f;
                    if (edge == 3 && (x + y) % 5 < 3)
                        own = new Color(255, 246, 214) * 0.62f;
                    else if (edge == 4 && (x + y) % 5 < 3)
                        light -= 0.08f;
                    break;
                case "hat":
                    light = dice < 16 ? 0.12f : dice < 34 ? -0.1f : ((x + 2 * y) & 3) == 0 ? 0.04f : 0f;
                    if (u == s - 1 || v == s - 1)
                        light -= 0.05f;
                    if (Edge(x, y) == 1)
                        light -= 0.08f;
                    break;
                case "boots":
                    light = Hash(x / 3, y / 3) % 100 < 26 ? -0.07f : dice < 10 ? 0.09f : 0f;
                    light += u == 0 || v == 0 ? 0.12f : u == s - 1 || v == s - 1 ? -0.13f : 0f;
                    if (u == 1 && v == 1)
                        light += 0.2f;
                    break;
                case "rug":
                    // knots that lean one way in one row and the other way in the next
                    bool leans = (cy & 1) == 0;
                    light = v == 0 && u == (leans ? 0 : s - 1) ? 0.2f : v == s - 1 && u == (leans ? s - 1 : 0) ? -0.22f : v == s - 1 ? -0.09f : u == 1 && v == 1 ? 0.05f : 0f;
                    break;
                case "ring":
                    light = u == 0 || v == 0 ? 0.22f : u == s - 1 || v == s - 1 ? -0.22f : 0f;
                    light += (x + y) / 5 % 9 == 2 ? 0.16f : 0f;
                    break;
                case "treat":
                    // a drop of icing in every square
                    bool isCorner = (u == 0 || u == s - 1) && (v == 0 || v == s - 1);
                    light = isCorner ? -0.24f : v == s - 1 ? -0.14f : v == 0 ? 0.08f : 0f;
                    if (v is 1 or 2 && u is >= 1 and <= 3 && u + v < 5)
                        light = 0.34f;
                    break;
                case "toy":
                    // short hair that falls down
                    int hair = Hash(x, y / 3) % 100;
                    light = hair < 18 ? 0.11f : hair < 40 ? -0.09f : 0f;
                    if (v == s - 1 && dice < 60)
                        light -= 0.08f;
                    if (Edge(x, y) == 1)
                        light -= 0.08f;
                    break;
                case "kite":
                    light = dice < 7 ? 0.14f : dice < 12 ? -0.06f : 0f;
                    int mx = w * s / 2, my = h * s / 2;
                    light += x == mx || y == my ? -0.16f : x == mx - 1 || y == my - 1 ? 0.13f : 0f;
                    if (u == s - 1 || v == s - 1)
                        light -= 0.05f;
                    break;
                default:
                    // light that slides over the glass
                    int streak = (x + y) % 26;
                    light = streak is 3 or 4 or 5 ? 0.2f : streak == 8 ? 0.12f : 0f;
                    light += u == 0 && v == 0 ? 0.16f : u == s - 1 && v == s - 1 ? -0.12f : 0f;
                    break;
            }
            return own ?? (light >= 0f ? Color.White * light : Color.Black * -light);
        }
    }

    /// <summary>The piece with its grain as one single picture, square by square: what the hands work with.</summary>
    private Color[] Compose()
    {
        CraftDesign design = _board.Design;
        if (_grainOf != design.Mold)
            Weave(design.Mold);
        int s = _side, wide = _trade.Width * s, tall = _trade.Height * s;
        var cloth = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                int cell = y / s * _trade.Width + x / s;
                Color under = _board.Mold[cell], over = _grain[(y + Rim) * (wide + 2 * Rim) + x + Rim];
                if (under.A == 0)
                    continue;
                Color paint = design.Cells[cell] == 0 ? under : CraftPaint.Shade(design.Dyes[design.Cells[cell]], under);
                float left = 1f - over.A / 255f;
                cloth[y * wide + x] = new Color((int)(paint.R * left + over.R), (int)(paint.G * left + over.G), (int)(paint.B * left + over.B), 255);
            }
        }
        return cloth;
    }

    /// <summary>One paper pattern: its drawing and its outline.</summary>
    private void Trace(int number)
    {
        if (_patternOf == number)
            return;
        _patternOf = number;
        Color[] mold = _trade.GetMold(number);
        (int wide, int tall) = (_trade.Width, _trade.Height);
        if (_ways > 1)
        {
            // what is painted here is the print of the cloth: the pattern is the garment itself
            Rectangle worn = FoldedPiece;
            Color[] whole = _trade.BuildPixels(CraftDesign.Blank(number, wide, tall), out int across, out _);
            (wide, tall) = (worn.Width, worn.Height);
            mold = new Color[wide * tall];
            for (int i = 0; i < mold.Length; i++)
                mold[i] = whole[(worn.Y + i / wide) * across + worn.X + i % wide];
        }
        var mask = new Color[mold.Length];
        for (int i = 0; i < mold.Length; i++)
            mask[i] = mold[i].A != 0 ? Color.White : Color.Transparent;
        _pattern ??= new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        _patternMask ??= new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        _pattern.SetData(mold);
        _patternMask.SetData(mask);
    }

    // ------------------------------------------------------------------ drawing
    public override void draw(SpriteBatch b)
    {
        Texture2D bits = WardrobeModule.Art(BitsAsset);
        DrawPainting(b, WardrobeModule.Art($"assets/workshop/table_{_trade.Key}.png"));
        if (!HidesPiece)
        {
            _live.Draw(b, Piece, Spot, Px);
            DrawCloth(b, BoxOf(Cloth), 1f);
        }
        DrawPatterns(b, bits);
        DrawPots(b, bits);
        DrawDrawer(b, bits);
        DrawTools(b, bits);
        DrawSign(b, bits);
        DrawCorners(b, bits);
        DrawOrder(b, bits);
        DrawStage(b, bits);
        DrawSparks(b);
        if (!IsBusy)
            DrawHand(b, bits);
        DrawWords(b);
        DrawDark(b);
        bool isWorking = _act == Act.Working && Over == Hands;
        if (!IsBusy && Over == Cloth || isWorking && _hands is { HidesHand: true })
            return;
        bool canGrab = isWorking ? _hands is { CanGrab: true } : !IsBusy && (Over is >= Cell and < Cell + CellsPerLeaf || Over is >= 0 and < 12 || Over is > Pot and <= Pot + Pots);
        drawMouse(b, false, canGrab ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>The piece on the table, as large as a box, with its shadow, its paint and its grain.</summary>
    private void DrawCloth(SpriteBatch b, Rectangle box, float strength)
    {
        CraftDesign shown = Shown;
        if (_grainOf != shown.Mold)
            Weave(shown.Mold);
        float size = box.Width / (float)(_trade.Width * _side);
        var corner = new Vector2(box.X - Rim * size, box.Y - Rim * size);
        b.Draw(_under!, corner, null, Color.White * strength, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        b.Draw(Piece, box, _trade.PreviewViews[0], Color.White * strength);
        b.Draw(_over!, corner, null, Color.White * strength, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
    }

    /// <summary>What the tool is about to paint, the line of the mirror and the tool itself, with the dye on its tip.</summary>
    private void DrawHand(SpriteBatch b, Texture2D bits)
    {
        Rectangle box = BoxOf(Cloth);
        if (_board.Twins != Twins.None)
        {
            if (_board.Twins != Twins.UpDown)
                Dashes(new Rectangle(box.Center.X - Px / 2, box.Y - 4 * Px, Math.Max(1, Px / 2), box.Height + 8 * Px));
            if (_board.Twins != Twins.Sides)
                Dashes(new Rectangle(box.X - 4 * Px, box.Center.Y - Px / 2, box.Width + 8 * Px, Math.Max(1, Px / 2)));
        }

        if (Over != Cloth || IsLeaving)
            return;
        DrawGhost(b, box);
        Point at = _usesKeys ? Hand : Mouse;
        Color dye = _board.Design.Dyes[_dye];
        float size = Math.Max(2f, Px - 1), busy = _isDown ? MathF.Sin((float)Age * 0.03f) * 0.06f : 0f;
        (Rectangle piece, Vector2 hot, Rectangle? tip) = _tool switch
        {
            Tool.Brush => (ToolPiece(0), new Vector2(1f, 14f), new Rectangle(0, 18, 16, 16)),
            Tool.Bucket => (ToolPiece(1), new Vector2(2f, 13f), new Rectangle(18, 18, 16, 16)),
            Tool.Sponge => (ToolPiece(2), new Vector2(7f, 12f), (Rectangle?)null),
            Tool.Dropper => (ToolPiece(3), new Vector2(1f, 14f), new Rectangle(54, 18, 16, 16)),
            Tool.Hand => (ToolPiece(7), new Vector2(8f, 7f), (Rectangle?)null),
            Tool.Stamp => (StampPiece, new Vector2(8f, 16f), (Rectangle?)null),
            _ => (ToolPiece((int)_tool), new Vector2(-3f, 18f), (Rectangle?)null),
        };
        var point = new Vector2(at.X, at.Y);
        b.Draw(bits, point + new Vector2(size, size * 1.5f), piece, Color.Black * 0.3f, busy, hot, size, SpriteEffects.None, 1f);
        b.Draw(bits, point, piece, Color.White, busy, hot, size, SpriteEffects.None, 1f);
        if (tip is { } wet)
            b.Draw(bits, point, wet, dye, busy, hot, size, SpriteEffects.None, 1f);

        void Dashes(Rectangle line)
        {
            bool isUp = line.Height > line.Width;
            int all = isUp ? line.Height : line.Width, step = 5 * Px, part = 3 * Px, slide = (int)(Age * 0.012) % 5 * Px / 2;
            for (int from = -slide; from < all; from += step)
            {
                int a = Math.Max(0, from), z = Math.Min(all, from + part);
                if (z <= a)
                    continue;
                Rectangle dash = isUp ? new Rectangle(line.X, line.Y + a, line.Width, z - a) : new Rectangle(line.X + a, line.Y, z - a, line.Height);
                b.Draw(Game1.staminaRect, new Rectangle(dash.X + Px / 2, dash.Y + Px / 2, dash.Width, dash.Height), Color.Black * 0.35f);
                b.Draw(Game1.staminaRect, dash, Thread);
            }
        }
    }

    private void DrawGhost(SpriteBatch b, Rectangle box)
    {
        int one = _side * Px, w = _trade.Width, h = _trade.Height, line = Math.Max(1, Px / 2);
        float beat = 0.5f + 0.5f * MathF.Sin((float)Age * 0.007f);
        Color fill = _tool switch
        {
            Tool.Sponge => Chalk * (0.42f + 0.12f * beat),
            Tool.Dropper or Tool.Hand => Color.Transparent,
            _ => _board.Design.Dyes[_dye] * (0.52f + 0.22f * beat),
        };
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!_marked[y * w + x])
                    continue;
                var cell = new Rectangle(box.X + x * one, box.Y + y * one, one, one);
                if (fill.A > 0)
                    b.Draw(Game1.staminaRect, cell, fill);
                // a chalk line only where the shape ends
                if (!Is(x - 1, y)) Side(cell.X, cell.Y, line, one);
                if (!Is(x + 1, y)) Side(cell.Right - line, cell.Y, line, one);
                if (!Is(x, y - 1)) Side(cell.X, cell.Y, one, line);
                if (!Is(x, y + 1)) Side(cell.X, cell.Bottom - line, one, line);
            }
        }

        bool Is(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && _marked[y * w + x];

        void Side(int x, int y, int wide, int tall)
        {
            b.Draw(Game1.staminaRect, new Rectangle(x + 1, y + 1, wide, tall), Color.Black * 0.4f);
            b.Draw(Game1.staminaRect, new Rectangle(x, y, wide, tall), Chalk * (0.75f + 0.25f * beat));
        }
    }

    // ------------------------------------------------------------------ around the piece
    private void DrawPatterns(SpriteBatch b, Texture2D bits)
    {
        Trace(Way0 * _cuts + _sheet);
        bool isClosed = _sheet >= _open;
        int w = _pattern!.Width, h = _pattern.Height;
        float size = MathF.Max(1f, MathF.Floor(28f * Px / Math.Max(w, h))), swell = SwellOf(MoldSheet);
        Vector2 middle = Spot(35f, 113f) - new Vector2(0f, swell * Px), half = new Vector2(w / 2f, h / 2f);
        for (int side = 0; side < 4; side++)
        {
            var away = new Vector2(side switch { 0 => -Px, 1 => Px, _ => 0 }, side switch { 2 => -Px, 3 => Px, _ => 0 });
            b.Draw(_patternMask!, middle + away, null, isClosed ? new Color(150, 116, 88) : InkBlue, 0f, half, size, SpriteEffects.None, 1f);
        }
        if (isClosed)
        {
            b.Draw(_patternMask!, middle, null, new Color(214, 186, 146), 0f, half, size, SpriteEffects.None, 1f);
            DrawPiece(b, bits, LockPiece, middle + new Vector2(MathF.Sin((float)Age * 0.02f) * swell * Px, 0f), Px * (1f + 0.15f * swell));
        }
        else
        {
            b.Draw(_pattern!, middle, null, Color.White, 0f, half, size, SpriteEffects.None, 1f);
        }
        DrawArrow(b, bits, MoldBefore, isBack: true);
        DrawArrow(b, bits, MoldAfter, isBack: false);

        // one dot for each pattern: the closed ones are pale
        float gap = Math.Min(4f, 46f / _cuts);
        for (int i = 0; i < _cuts; i++)
        {
            bool isHere = i == _sheet, isOnTable = i == Cut0;
            Vector2 at = Spot(35f + (i - (_cuts - 1) / 2f) * gap, 135.5f);
            int side = isHere ? 3 * Px : Math.Max(2, 3 * Px / 2);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - side / 2, (int)at.Y - side / 2, side, side), isOnTable ? new Color(190, 52, 52) : isHere ? new Color(96, 60, 44) : i < _open ? new Color(140, 98, 66) : new Color(206, 178, 140));
        }

        if (_ways > 1)
        {
            Rectangle box = BoxOf(Way);
            DrawPiece(b, bits, WayPiece, new Vector2(box.Center.X, box.Center.Y), Px * (0.9f + 0.14f * SwellOf(Way)), 0f, SwellOf(Way) * (float)Age * 0.004f);
        }
        if (_live.HasFriends)
        {
            Rectangle box = BoxOf(Model);
            var at = new Vector2(box.Center.X, box.Center.Y);
            float scale = 9f * Px / CloudMedallion.SmallReach * (1f + 0.1f * SwellOf(Model));
            if (_live.NextWearer is { } next)
                CloudMedallion.DrawSmall(b, next, SwellOf(Model) > 0.5f ? CloudIcons.Happy : CloudIcons.Neutral, SkyKind.Home, CloudMood.Day, at, 1f, 1f, Now, SwellOf(Model) * 2f, -1f, scale);
            else
                CloudMedallion.DrawSmall(b, Game1.player, SkyKind.Home, CloudMood.Day, at, 1f, 1f, Now, SwellOf(Model) * 2f, scale);
        }
    }

    /// <summary>A pot, a spool, a ball of yarn...: its dye and what holds it.</summary>
    private void DrawPot(SpriteBatch b, Texture2D bits, Vector2 middle, Color dye, float size, float strength)
    {
        Rectangle fill = new(PotKind * 18, 36, 16, 16), over = new(PotKind * 18, 54, 16, 16);
        var origin = new Vector2(8f, 8f);
        b.Draw(bits, middle + new Vector2(0f, size * 1.5f), over, Color.Black * (0.32f * strength), 0f, origin, size, SpriteEffects.None, 1f);
        b.Draw(bits, middle, fill, dye * strength, 0f, origin, size, SpriteEffects.None, 1f);
        b.Draw(bits, middle, over, Color.White * strength, 0f, origin, size, SpriteEffects.None, 1f);
    }

    private void DrawPots(SpriteBatch b, Texture2D bits)
    {
        Color[] dyes = Shown.Dyes;
        bool usesThree = _page == Page.Cloths && !IsBusy;
        for (int i = 1; i <= Pots; i++)
        {
            Rectangle box = BoxOf(Pot + i);
            float swell = SwellOf(Pot + i);
            var middle = new Vector2(box.Center.X, box.Center.Y - swell * 1.5f * Px);
            if (i == _dye)
            {
                // the one in the hand stands on a lit shelf
                b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, box.Width, box.Height), Gold * 0.3f);
                b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Bottom - Px, box.Width, Px), Gold);
                middle += new Vector2(MathF.Sin(_stir * 9f) * _stir * Px * 0.5f, -Px);
            }
            DrawPot(b, bits, middle, dyes[i], Px, 1f);
            int place = i == _dye ? 1 : i == _second ? 2 : i == _third ? 3 : 0;
            if (usesThree && place > 0)
                DrawNumber(b, place, new Vector2(box.Right - 2.5f * Px, box.Bottom - 3.5f * Px));
        }
    }

    /// <summary>A small number on a dark tag.</summary>
    private void DrawNumber(SpriteBatch b, int number, Vector2 middle)
    {
        float size = Math.Max(2f, Px * 0.6f);
        int wide = Utility.getWidthOfTinyDigitString(number, size), tall = (int)(7f * size);
        b.Draw(Game1.staminaRect, new Rectangle((int)middle.X - wide / 2 - Px / 2, (int)middle.Y - tall / 2 - Px / 2, wide + Px, tall + Px), new Color(56, 26, 30));
        Utility.drawTinyDigits(number, b, new Vector2(middle.X - wide / 2f, middle.Y - tall / 2f), size, 1f, Gold);
    }

    private void DrawTools(SpriteBatch b, Texture2D bits)
    {
        for (int i = 0; i < 12; i++)
        {
            Rectangle box = BoxOf(i);
            float swell = SwellOf(i);
            bool isInHand = i < Mirror && _tool == (Tool)i, can = i switch { Back => _board.CanUndo, Forth => _board.CanRedo, Wash => _board.IsPainted, _ => true };
            var middle = new Vector2(box.Center.X, box.Center.Y - swell * 1.5f * Px);
            if (isInHand || i == Mirror && _board.Twins != Twins.None)
            {
                b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y + 2 * Px, box.Width, box.Height - 3 * Px), Gold * 0.26f);
                b.Draw(Game1.staminaRect, new Rectangle(box.X + 2 * Px, box.Bottom - Px, box.Width - 4 * Px, Px), Gold);
            }
            DrawPiece(b, bits, ToolPiece(i), middle, Px, swell * Px, i is Mirror or Wash or Back or Forth ? 0f : swell * -0.05f, SpriteEffects.None, can ? 1f : 0.38f);
            if (i is 0 or 1 or 3)
                b.Draw(bits, middle - new Vector2(0f, swell * Px * 0.5f), new Rectangle(i * 18, 18, 16, 16), _board.Design.Dyes[_dye], swell * -0.05f, new Vector2(8f, 8f), Px, SpriteEffects.None, 1f);
            if (i == Mirror && _board.Twins != Twins.None)
            {
                // the glass of the mirror shows which way it repeats
                Vector2 glass = middle + new Vector2(2f, -2.5f) * Px;
                if (_board.Twins != Twins.UpDown)
                    b.Draw(Game1.staminaRect, new Rectangle((int)glass.X - Px / 2, (int)glass.Y - 3 * Px, Px, 6 * Px), new Color(200, 48, 56));
                if (_board.Twins != Twins.Sides)
                    b.Draw(Game1.staminaRect, new Rectangle((int)glass.X - 3 * Px, (int)glass.Y - Px / 2, 6 * Px, Px), new Color(200, 48, 56));
            }
            if (i is 5 or 6 && _isFull && isInHand)
                b.Draw(Game1.staminaRect, new Rectangle((int)middle.X - 3 * Px, (int)middle.Y - 2 * Px, 6 * Px, 5 * Px), _board.Design.Dyes[_dye]);
            if (isInHand && _size > 1 && _tool is Tool.Brush or Tool.Sponge or Tool.Line or Tool.Box or Tool.Circle && isInHand)
                DrawNumber(b, _size, new Vector2(box.Right - 3f * Px, box.Bottom - 5f * Px));
        }
    }

    /// <summary>The wooden plaque that starts the work: the material, what is going to be done and the quill to sign it.</summary>
    private void DrawSign(SpriteBatch b, Texture2D bits)
    {
        Rectangle box = BoxOf(Sign);
        float swell = SwellOf(Sign);
        int have = Game1.player.Items.CountId(_trade.MaterialId);
        var middle = new Vector2(box.Center.X, box.Center.Y - swell * Px);
        DrawPiece(b, bits, PlaquePiece, middle, Px, swell * Px);
        middle.Y -= swell * Px * 0.5f;

        Rectangle material = _material.GetSourceRect();
        Vector2 at = middle + new Vector2(-36f, -0.5f) * Px;
        float fit = 13f * Px / Math.Max(material.Width, material.Height);
        b.Draw(_material.GetTexture(), at + new Vector2(Px / 2f, Px), material, Color.Black * 0.3f, 0f, new Vector2(material.Width / 2f, material.Height / 2f), fit, SpriteEffects.None, 1f);
        b.Draw(_material.GetTexture(), at, material, Color.White * (have > 0 ? 1f : 0.45f), 0f, new Vector2(material.Width / 2f, material.Height / 2f), fit, SpriteEffects.None, 1f);
        float digits = Math.Max(2f, Px * 0.75f);
        int count = Math.Min(have, 999);
        Utility.drawTinyDigits(count, b, at + new Vector2(8f * Px - Utility.getWidthOfTinyDigitString(count, digits), 8f * Px - 7f * digits), digits, 1f, have > 0 ? Color.White : new Color(255, 120, 110));

        // large letters, as large as the plaque lets them be
        var edge = new Color(86, 34, 22);
        if (_makeOf != Px)
            (_makeOf, _makeSize) = (Px, DuoInk.Fitting(_makeText, 1.4f * Px / 4f, 55 * Px, 19 * Px));
        int wide = DuoInk.Letters(null, _makeText, 0, 0, _makeSize, Color.White, edge), high = DuoInk.LettersHeight(_makeText, _makeSize);
        DuoInk.Letters(b, _makeText, (int)(middle.X + 3f * Px - wide / 2f), (int)(middle.Y - high / 2f), _makeSize, have > 0 ? Color.Lerp(new Color(255, 244, 214), new Color(255, 222, 120), swell) : new Color(226, 196, 160), edge);
        float write = swell * MathF.Sin((float)Age * 0.012f);
        DrawPiece(b, bits, QuillPiece, middle + new Vector2(39f + write, -2f - swell * 2f) * Px, Px * 0.9f, 0f, write * 0.12f);
    }

    private void DrawCorners(SpriteBatch b, Texture2D bits)
    {
        Rectangle close = BoxOf(Close);
        DrawPiece(b, Game1.mouseCursors, ClosePiece, new Vector2(close.Center.X, close.Center.Y), Px * (0.95f + 0.16f * SwellOf(Close)));
    }
}
