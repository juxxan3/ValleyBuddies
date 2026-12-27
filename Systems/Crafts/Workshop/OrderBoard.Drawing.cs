using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

// How the board looks: the wall, the notes, the letter in the hand and what is under it.
internal sealed partial class OrderBoard
{
    private const string PaintingAsset = "assets/workshop/orders.png";

    // where the painter left each loose piece
    internal static readonly Rectangle ReadyPiece = new(289, 309, 19, 24);

    private static readonly Rectangle
        PhotoPiece = new(361, 225, 38, 42), BigPhotoPiece = new(85, 225, 72, 80), DrawingPiece = new(1, 225, 82, 82), PursePiece = new(310, 309, 20, 20),
        AlmanacPiece = new(332, 309, 20, 20), PlaquePiece = new(155, 309, 132, 24), SlatePiece = new(1, 309, 50, 32), DonePiece = new(180, 343, 11, 9), CrayonPiece = new(249, 343, 20, 7),
        BoxShutPiece = new(253, 225, 52, 56), BoxOpenPiece = new(307, 225, 52, 56), GiftPiece = new(457, 309, 16, 16), ClosePiece = new(337, 494, 12, 12);

    private static readonly Rectangle[]
        NotePieces = { new(211, 113, 72, 98), new(285, 113, 72, 98), new(359, 113, 72, 98) },
        LetterPieces = { new(1, 1, 208, 110), new(211, 1, 208, 110), new(1, 113, 208, 110) },
        ScrawlPieces = { new(53, 309, 24, 30), new(79, 309, 24, 30), new(105, 309, 24, 30) },
        PinPieces = { new(115, 343, 9, 11), new(126, 343, 9, 11), new(137, 343, 9, 11), new(148, 343, 9, 11) },
        PegPieces = { new(159, 343, 5, 10), new(166, 343, 5, 10), new(173, 343, 5, 10) },
        TapePieces = { new(193, 343, 26, 9), new(221, 343, 26, 9) },
        PlanePieces = { new(401, 309, 26, 16), new(429, 309, 26, 16) };

    private static readonly Color Heading = new(255, 214, 122), HeadingEdge = new(112, 30, 40), Carved = new(255, 244, 214), CarvedEdge = new(86, 34, 22), Chalk = new(232, 238, 228), Right = new(58, 122, 62);

    private static Texture2D Bits => WardrobeModule.Art(BitsAsset);

    /// <summary>Whole pixels of the window for each dot of a small picture, so that all its dots are the same size.</summary>
    private int Fine(float size) => Math.Max(1, (int)(Px * size + 0.01f));

    /// <summary>How near the note is that has been taken down: 0 on the board, 1 in the hand.</summary>
    private float Near => _open == null ? 0f : _scene != Scene.None ? SceneDark : _shutAt >= 0 ? 1f - Ease((float)Math.Clamp((Age - _shutAt) / HangMs, 0, 1)) : Ease((float)Math.Clamp((Age - _openAt) / UnpinMs, 0, 1));

    public override void draw(SpriteBatch b)
    {
        DrawPainting(b, WardrobeModule.Art(PaintingAsset));
        DrawWall(b);
        DrawLine(b);
        foreach (Leaf leaf in _leaves)
            DrawNote(b, leaf);
        if (_leaves.Count == 0)
        {
            PaperSign.DrawCard(b, Px, Box(58, 56, 146, 44));
            Words(I18n.Get(TogetherOptions.Current.Orders ? "order.none" : "order.off"), 118).Draw(b, Spot(131f, 78f), PaperSign.Ink);
        }

        float near = Near;
        if (near > 0f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark * (0.62f * near));
        if (_scene != Scene.None)
            DrawScene(b);
        else if (_open is { } open)
            DrawLetter(b, open, near);

        if (_scene == Scene.None)
        {
            Rectangle close = BoxOf(Close);
            DrawPiece(b, Game1.mouseCursors, ClosePiece, close.Center.ToVector2(), Px * (0.95f + 0.16f * SwellOf(Close)));
        }
        DrawStrip(b);
        DrawSparks(b);
        DrawDark(b);
        drawMouse(b, ignore_transparency: true, _scene == Scene.None && (Over is >= Note and < Note + OrderBook.Most or Sheet || Over == Which && _pieces.Count > 1) ? DevicePieces.GrabCursor : -1);
    }

    // ------------------------------------------------------------------ the wall
    private void DrawWall(SpriteBatch b)
    {
        // the lamp is never quite still
        float flame = 0.16f + 0.02f * MathF.Sin((float)Age * 0.0051f) + 0.012f * MathF.Sin((float)Age * 0.0173f);
        DuoInk.Soft(b, Spot(286f, 72f), 96f * Px, 84f * Px, new Color(255, 206, 120), flame);
        DuoInk.Soft(b, Spot(286f, 69f), 30f * Px, 30f * Px, new Color(255, 232, 170), flame * 1.6f);

        // the sign, with its name carved
        DrawPiece(b, Bits, PlaquePiece, Spot(131f, 12f), Px, Px * 0.5f);
        DrawLarge(b, I18n.Get("order.title"), Spot(131f, 13f), 1.05f, 96, 14, Carved, CarvedEdge);

        // how many it has been
        float swell = SwellOf(Slate);
        Vector2 slate = Spot(287f, 38f) + new Vector2(0f, -swell * Px * 0.5f);
        DrawPiece(b, Bits, SlatePiece, slate, Px, swell * Px);
        slate.Y -= swell * Px * 0.5f;
        int count = OrderBook.Count;
        float digits = MathF.Floor(Px * (count < 100 ? 1.75f : 1.3f)), wide = Utility.getWidthOfTinyDigitString(count, digits), left = slate.X - (13f * Px + wide) / 2f;
        b.Draw(Bits, Whole(new Vector2(left, slate.Y - 4.5f * Px)), DonePiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        Utility.drawTinyDigits(count, b, Whole(new Vector2(left + 13f * Px, slate.Y - 3.5f * digits)), digits, 1f, Chalk);

        // the letterbox opens its mouth for whoever has something to put in it
        float over = SwellOf(Letterbox), chew = _boxOpenUntil > Age ? MathF.Abs(MathF.Sin((float)(_boxOpenUntil - Age) * 0.012f)) * Math.Min(1f, (float)(_boxOpenUntil - Age) / 500f) : 0f;
        var stretch = new Vector2(1f - 0.05f * chew, 1f + 0.07f * chew);
        Rectangle box = _boxOpenUntil > Age || over > 0.5f ? BoxOpenPiece : BoxShutPiece;
        Vector2 foot = Spot(290f, 147f) + new Vector2(ShakeOf(Letterbox), 0f);
        b.Draw(Bits, foot + new Vector2(1.5f * Px, Px), box, Color.Black * 0.3f, 0f, new Vector2(26f, 56f), stretch * Px, SpriteEffects.None, 1f);
        b.Draw(Bits, foot, box, Color.White, 0f, new Vector2(26f, 56f), stretch * Px, SpriteEffects.None, 1f);
    }

    /// <summary>Where the string is at each place: it hangs a little between one nail and the next.</summary>
    private static float StringAt(float x)
    {
        for (int i = 1; i < Nails.Length; i++)
        {
            if (x <= Nails[i])
                return 146f + 2f * MathF.Sin(MathF.PI * (x - Nails[i - 1]) / (Nails[i] - Nails[i - 1]));
        }
        return 146f;
    }

    private static readonly float[] Nails = { 0f, 68f, 136f, 204f, 263f };

    /// <summary>What made somebody happy hangs from its peg and moves with the air.</summary>
    private void DrawLine(SpriteBatch b)
    {
        for (int i = 0; i < _line.Count; i++)
        {
            ShowPiece piece = _line[i].Piece;
            int id = Hanging + i;
            float x = 18f + i * 32f, y = StringAt(x), swell = SwellOf(id), turn = MathF.Sin((float)Age * 0.0014f + i * 1.7f) * 0.03f;
            double since = i == _line.Count - 1 ? Age - _hungAt : 100000;
            if (since < 0)
                continue;
            // the new one falls to its place and goes on swinging
            float fall = (float)Math.Clamp(1 - since / 260, 0, 1);
            if (since < 2400)
                turn += MathF.Exp(-(float)since / 620f) * MathF.Sin((float)since * 0.011f) * 0.5f;
            double push = SinceShake(id);
            if (push < 2400)
                turn += MathF.Exp(-(float)push / 560f) * MathF.Sin((float)push * 0.013f) * 0.42f;
            turn += swell * MathF.Sin((float)(Age - _overSince) * 0.006f) * 0.06f;

            float size = Fine(Math.Min(1f, Math.Min(16.6f / Math.Max(1, piece.Filled.Height), 27f / Math.Max(1, piece.Filled.Width))));
            Vector2 peg = Spot(x, y + 3f - fall * fall * 20f), toMiddle = new Vector2(piece.Wide / 2f - piece.Filled.Center.X, piece.Tall / 2f - piece.Filled.Y) * size;
            var middle = peg + new Vector2(toMiddle.X * MathF.Cos(turn) - toMiddle.Y * MathF.Sin(turn), toMiddle.X * MathF.Sin(turn) + toMiddle.Y * MathF.Cos(turn));
            piece.Draw(b, middle + new Vector2(Px, 1.5f * Px), size, Color.Black * (0.28f * (1f - fall)), turn);
            piece.Draw(b, middle, size, Color.White * (1f - fall * 0.6f), turn, swell);
            b.Draw(Bits, Whole(Spot(x - 2.5f, y - 3f - fall * fall * 20f)), PegPieces[i % PegPieces.Length], Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        }
    }

    // ------------------------------------------------------------------ the notes on the board
    private void DrawPin(SpriteBatch b, Leaf leaf, Vector2 at)
        => DrawPiece(b, Bits, PinPieces[leaf.Order.Look % PinPieces.Length], at - new Vector2(0f, 3f * Px), Px, Px * 0.4f);

    private void DrawNote(SpriteBatch b, Leaf leaf)
    {
        double since = leaf.PinnedAt < 0 ? 100000 : Age - leaf.PinnedAt;
        if (since < -FlyMs)
            return;
        int id = Note + leaf.Place;
        Point corner = CornerOf(leaf.Place);
        Vector2 pin = Spot(corner.X + 36, corner.Y + 2), to = pin;
        if (leaf == _open)
        {
            DrawPin(b, leaf, pin);
            return;
        }

        float swell = SwellOf(id), turn = 0f, size = 1f;
        if (since < 0)
        {
            // it comes flying through the air, and is pinned
            float t = Ease((float)(1 + since / FlyMs));
            (turn, size) = ((1f - t) * -0.9f, 1.55f - 0.55f * t);
            to = Vector2.Lerp(Spot(330f, -40f), pin, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 22f * Px);
        }
        else
        {
            if (since < 2000)
                turn = MathF.Exp(-(float)since / 300f) * MathF.Cos((float)since * 0.02f) * 0.10f;
            // it moves when somebody goes by, and is quiet again
            double look = Age - _overSince;
            if (swell > 0.01f && look < 2400)
                turn += swell * MathF.Exp(-(float)look / 520f) * MathF.Sin((float)look * 0.013f) * 0.05f;
            to.Y -= swell * Px;
        }

        bool isBent = MathF.Abs(turn) > 0.0008f || size != 1f;
        if (isBent)
            Bend(b, pin, turn, size, to);
        Vector2 o = Spot(corner.X, corner.Y) + (isBent ? Vector2.Zero : to - pin);
        Order order = leaf.Order;
        Rectangle paper = NotePieces[order.Paper];
        b.Draw(Bits, o + new Vector2(1.5f + swell, 2f + 1.5f * swell) * Px, paper, Color.Black * 0.26f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        Put(paper, 0f, 0f);
        DrawPhoto(b, order.Who, o + new Vector2(4f, 7f) * Px, PhotoPiece, 32, 3, leaf.HasReady ? CloudIcons.Happy : CloudIcons.Neutral);
        Put(ScrawlPieces[order.Look / 3 % 3], 45f, 11f);
        Words(order.Name, 66).Draw(b, o + new Vector2(36f, 54.5f) * Px, PaperSign.Ink);
        Put(PursePiece, 8f, 61f);
        Words(I18n.Get("crafts.price.gold", new { gold = order.Pay }), 36).Draw(b, o + new Vector2(18.5f, 87f) * Px, PaperSign.Ink);
        leaf.Small.Draw(b, Whole(o + new Vector2(37f, 62f) * Px), Px);
        if (leaf.IsPinned && !leaf.Small.IsDone && since > 160)
            DrawCrayon(b, leaf.Small, o + new Vector2(37f, 62f) * Px, 0.75f);
        if (leaf.HasReady)
        {
            float beat = 1f + 0.06f * MathF.Sin((float)Age * 0.006f);
            DrawPiece(b, Bits, ReadyPiece, o + new Vector2(66f, 4f) * Px, Px * beat, Px * 0.5f, 0.12f * MathF.Sin((float)Age * 0.0023f));
        }
        int left = order.Until - OrderBook.Today;
        if (left <= 3)
            DrawDays(b, o + new Vector2(5f, 5f) * Px, left);
        DrawPin(b, leaf, o + new Vector2(36f, 2f) * Px);
        if (isBent)
            Unbend(b);

        void Put(Rectangle piece, float x, float y) => b.Draw(Bits, Whole(o + new Vector2(x, y) * Px), piece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
    }

    /// <summary>A photo of them, with the sky of the valley behind. What is seen in it is a square that starts at the same distance on both sides.</summary>
    private void DrawPhoto(SpriteBatch b, string who, Vector2 corner, Rectangle frame, int hole, int edge, int face)
    {
        corner = Whole(corner);
        b.Draw(Bits, corner, frame, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (FaceOf(who) is { } portrait)
            b.Draw(portrait, corner + new Vector2(edge * Px), CloudMedallion.FaceOf(portrait, face), Color.White, 0f, Vector2.Zero, hole * Px / 64f, SpriteEffects.None, 1f);
    }

    /// <summary>The leaf of a calendar with the days that are left.</summary>
    private void DrawDays(SpriteBatch b, Vector2 middle, int left)
    {
        bool isLast = left <= 0;
        float beat = isLast ? 1f + 0.07f * MathF.Sin((float)Age * 0.008f) : 1f, digits = MathF.Floor(Px * 1.3f);
        DrawPiece(b, Bits, AlmanacPiece, middle, Px * beat, Px * 0.5f);
        int days = Math.Max(0, left);
        Utility.drawTinyDigits(days, b, Whole(middle + new Vector2(-Utility.getWidthOfTinyDigitString(days, digits) / 2f + Px * 0.5f, -1.4f * Px)), digits, 1f, isLast ? new Color(255, 120, 104) : Color.White);
    }

    /// <summary>The crayon that is drawing, with its tip on the last thing it drew.</summary>
    private void DrawCrayon(SpriteBatch b, OrderSketch drawing, Vector2 corner, float size)
    {
        Vector2 tip = corner + drawing.Tip * Px;
        var grip = new Vector2(0.5f, 3.5f);
        b.Draw(Bits, tip + new Vector2(2f * Px, 2f * Px), CrayonPiece, Color.Black * 0.28f, -0.72f, grip, Px * size, SpriteEffects.None, 1f);
        b.Draw(Bits, tip, CrayonPiece, drawing.Crayon, -0.8f + 0.06f * MathF.Sin((float)Age * 0.03f), grip, Px * size, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ the note in the hand
    private void DrawLetter(SpriteBatch b, Leaf leaf, float near)
    {
        Order order = leaf.Order;
        double since = Age - _openAt;
        Vector2 middle = Spot(114f, 65f), board = Spot(CornerOf(leaf.Place).X + 36, CornerOf(leaf.Place).Y + 49);

        // the drawing comes from the side, under the letter
        float beside = _shutAt >= 0 ? near : Ease((float)Math.Clamp((since - 110) / 270, 0, 1));
        if (beside > 0f && _drawing is { } drawing)
        {
            Vector2 sheet = Spot(226f + (1f - beside) * 96f, 6f), look = new(0f, -SwellOf(Sheet) * Px * 0.5f);
            b.Draw(Bits, Whole(sheet + new Vector2(2f * Px, 2.5f * Px)), DrawingPiece, Color.Black * (0.3f * beside), 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            b.Draw(Bits, Whole(sheet + look), DrawingPiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            Vector2 corner = Whole(sheet + look + new Vector2(9f, 10f) * Px);
            drawing.Draw(b, corner, Px);
            if (_isDrawingPinned)
                DrawPiece(b, Bits, PinPieces[(order.Look + 1) % PinPieces.Length], sheet + new Vector2(41f, 3f) * Px, Px, Px * 0.4f);
            if (_shutAt < 0 && Age >= _drawingAt && !drawing.IsDone)
                DrawCrayon(b, drawing, corner, 1.25f);
        }

        bool isBent = near < 1f;
        if (isBent)
            Bend(b, middle, (1f - near) * -0.10f, 0.35f + 0.65f * near, Vector2.Lerp(board, middle, near));
        DrawPaper(b, order, _shutAt >= 0 ? CloudIcons.Neutral : Over == Refuse ? CloudIcons.Sad : Over == Send && CanSend ? CloudIcons.Love : CanSend || _spoken < _letters && _spoken % 24 > 11 ? CloudIcons.Happy : CloudIcons.Neutral);
        if (isBent)
            Unbend(b);

        if (_shutAt >= 0)
            return;
        DrawCompare(b, order, (float)Math.Clamp((since - 300) / 240, 0, 1));
        DrawPlates(b, leaf, since);
    }

    /// <summary>The letter itself, with everything that is written or taped on it.</summary>
    private void DrawPaper(SpriteBatch b, Order order, int face)
    {
        Rectangle paper = LetterPieces[order.Paper];
        b.Draw(Bits, Spot(12f, 13f), paper, Color.Black * 0.34f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Bits, Spot(10f, 10f), paper, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Bits, Spot(16.5f, 15f), BigPhotoPiece, Color.Black * 0.2f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawPhoto(b, order.Who, Spot(15f, 13f), BigPhotoPiece, 64, 4, face);
        b.Draw(Bits, Spot(51f, 13f), TapePieces[order.Look % 2], Color.White, -0.07f, new Vector2(13f, 4.5f), Px, SpriteEffects.None, 1f);
        DrawLarge(b, order.Name, Spot(152f, 21.5f), 1.1f, 116, 15, Heading, HeadingEdge);
        DrawWhatTheySay(b, order);
        DrawPay(b, order);
    }

    /// <summary>What they want, in their words, and under them what it has to have.</summary>
    private void DrawWhatTheySay(SpriteBatch b, Order order)
    {
        const int left = 93, wide = 119, top = 31, bottom = 117;
        if (_words == null)
        {
            _words = CloudText.InRoom(order.Ask, wide * Px, Px);
            _letters = 0;
            foreach (string row in _words.Rows)
                _letters += row.Length;
            _goals.Clear();
            _goals.AddRange(order.Goals);
        }

        // that somebody has painted it themselves goes without saying when there is no room to say it
        float row0 = 0f, room = 0f;
        for (int tries = 0; tries < 2; tries++)
        {
            room = 0f;
            foreach (OrderGoal goal in _goals)
                room += RowOf(goal) + 1f;
            row0 = bottom - room;
            if (_goals.Count < 2 || top + _words.Height / Px + 3f <= row0 || !_goals.Remove(OrderGoal.Hand))
                break;
        }

        // on the lines of the paper, if the letters of this language are not too tall for them
        int lines = (int)((row0 - 5f - FirstLine) / LineStep) + 1, spare = lines - _words.Rows.Length;
        if (spare >= 0 && _words.CanStandOn(LineStep * Px))
            _words.DrawOn(b, Spot(left, FirstLine + (int)(spare * 0.4f) * LineStep), LineStep * Px, PaperSign.Ink, _spoken);
        else
            _words.DrawLeft(b, Spot(left, top + Math.Max(0f, (row0 - 4f - top - _words.Height / Px) * 0.35f)), PaperSign.Ink, _spoken);
        for (float x = left; x < left + wide; x += 4f)
            b.Draw(Game1.staminaRect, new Rectangle((int)Spot(x, 0f).X, (int)Spot(0f, row0 - 2.5f).Y, 2 * Px, Math.Max(1, Px / 2)), PaperSign.Pale * 0.5f);
        float y = row0;
        foreach (OrderGoal goal in _goals)
        {
            float tall = RowOf(goal);
            bool isMet = Chosen is { } piece && piece.Fit.Has(goal);
            Vector2 at = Spot(left + 4.5f, y + tall / 2f);
            int side = 8 * Px;
            var box = new Rectangle((int)at.X - side / 2, (int)at.Y - side / 2, side, side);
            b.Draw(Game1.staminaRect, box, PaperSign.Pale * 0.75f);
            b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + Px, side - 2 * Px, side - 2 * Px), new Color(255, 250, 236));
            if (isMet)
                b.Draw(Bits, at + new Vector2(Px, -1.5f * Px), DonePiece, Color.White, 0f, new Vector2(5.5f, 4.5f), Px * (1f + 0.05f * MathF.Sin((float)Age * 0.005f)), SpriteEffects.None, 1f);
            CloudText words = Words(order.Say(goal), wide - 14);
            words.DrawLeft(b, new Vector2(Spot(left + 12f, 0f).X, at.Y - words.Height / 2f), isMet ? Right : PaperSign.Ink);
            y += tall + 1f;
        }

        float RowOf(OrderGoal goal) => Math.Max(9f, Words(order.Say(goal), wide - 14).Height / Px + 2f);
    }

    /// <summary>Where the paper has the first line to write on, and how far each is from the next.</summary>
    private const int FirstLine = 36, LineStep = 8;

    private readonly List<OrderGoal> _goals = new();

    /// <summary>What they will pay and, if they have something of their own to give, the little box where it comes.</summary>
    private void DrawPay(SpriteBatch b, Order order)
    {
        bool hasGift = OrderWishes.Gifts.ContainsKey(order.Who);
        float swell = SwellOf(Purse);
        DrawPiece(b, Bits, PursePiece, Spot(27f, 106f), Px, swell * Px);
        CloudText gold = Words(I18n.Get("crafts.price.gold", new { gold = order.Pay }), 40);
        gold.DrawLeft(b, new Vector2(Spot(39f, 0f).X, Spot(0f, 107f).Y - gold.Height / 2f), PaperSign.Ink);
        if (hasGift)
            DrawPiece(b, Bits, GiftPiece, Spot(79f, 106f) - new Vector2(0f, swell * MathF.Abs(MathF.Sin((float)Age * 0.008f)) * 2f * Px), Px, swell * Px, MathF.Sin((float)Age * 0.0019f) * 0.05f);
    }

    /// <summary>Under the drawing, the days that are left and the piece that would be sent, to compare them.</summary>
    private void DrawCompare(SpriteBatch b, Order order, float open)
    {
        if (open <= 0f)
            return;
        DrawDays(b, Spot(236f, 106f + (1f - open) * 10f), order.Until - OrderBook.Today);
        Vector2 at = Spot(281f, 106f + (1f - open) * 10f) + new Vector2(ShakeOf(Which), -SwellOf(Which) * Px);
        if (_shown is not { } piece || Chosen is not { } chosen)
        {
            // nothing in the bag: the outline of what is missing
            Rectangle icon = TradesBook.IconOf(order.Trade);
            float size = Fine(2.25f);
            foreach ((int dx, int dy) in Sides)
                b.Draw(WardrobeModule.Art(TradesBook.BitsAsset), at + new Vector2(dx, dy) * Px, icon, Carved * (0.5f * open), 0f, new Vector2(4.5f, 4.5f), size, SpriteEffects.None, 1f);
            b.Draw(WardrobeModule.Art(TradesBook.BitsAsset), at, icon, new Color(40, 24, 40) * (0.9f * open), 0f, new Vector2(4.5f, 4.5f), size, SpriteEffects.None, 1f);
            return;
        }

        Rectangle filled = piece.Filled;
        float larger = Math.Max(1f, MathF.Floor(Math.Min(2f * Px, Math.Min(46f * Px / Math.Max(1, filled.Width), 28f * Px / Math.Max(1, filled.Height)))));
        Vector2 center = at + new Vector2(piece.Wide / 2f - filled.Center.X, piece.Tall / 2f - filled.Center.Y) * larger;
        bool isGood = chosen.Fit.IsGood;
        if (isGood)
            StageLight.Draw(b, at, Px * 0.42f, new Color(255, 214, 130) * (0.6f * open), Now);
        piece.Draw(b, center + new Vector2(Px, 1.5f * Px), larger, Color.Black * (0.35f * open));
        piece.Draw(b, center, larger, Color.White * open, 0f, isGood ? 0.75f + 0.25f * MathF.Sin((float)Age * 0.005f) : 0.25f);
        if (isGood)
            DrawPiece(b, Bits, ReadyPiece, at + new Vector2(24f, -6f) * Px, Px, Px * 0.5f, 0.1f * MathF.Sin((float)Age * 0.003f));
        // one dot for each piece that could be compared
        for (int i = 0; i < _pieces.Count && _pieces.Count > 1; i++)
        {
            int side = i == _chosen ? 3 * Px : 2 * Px;
            Vector2 dot = at + new Vector2((i - (_pieces.Count - 1) / 2f) * 5f * Px, 17f * Px);
            b.Draw(Game1.staminaRect, new Rectangle((int)dot.X - side / 2, (int)dot.Y - side / 2, side, side), (_pieces[i].Fit.IsGood ? new Color(150, 214, 120) : Carved) * ((i == _chosen ? 1f : 0.6f) * open));
        }
    }

    private static readonly (int X, int Y)[] Sides = { (-1, 0), (1, 0), (0, -1), (0, 1) };

    /// <summary>What can be done with it: each choice is a thing on a round of wood, with its name under it.</summary>
    private void DrawPlates(SpriteBatch b, Leaf leaf, double since)
    {
        for (int i = 0; i < 4; i++)
        {
            int id = Table + i;
            float open = Ease((float)Math.Clamp((since - 360 - i * 90) / 230, 0, 1)), swell = SwellOf(id);
            if (open <= 0f)
                continue;
            bool isReady = id != Send || CanSend;
            float hop = swell * MathF.Abs(MathF.Sin((float)Age * 0.007f));
            if (id == Send && isReady)
                StageLight.Draw(b, new Vector2(BoxOf(id).Center.X, BoxOf(id).Center.Y), Px * 0.36f * open, new Color(255, 206, 110) * 0.75f, Now);
            (Vector2 middle, _) = DrawRound(b, id, open, isReady ? null : new Color(176, 164, 164));
            switch (id)
            {
                case Table:
                    DrawPiece(b, WardrobeModule.Art(TradesBook.BitsAsset), TradesBook.IconOf(leaf.Order.Trade), middle, Fine(1.5f) * open, hop * Px);
                    break;
                case Send:
                    DrawPiece(b, Bits, GiftPiece, middle - new Vector2(0f, hop * Px), Px * open, hop * Px, 0f, SpriteEffects.None, isReady ? 1f : 0.45f);
                    break;
                case Refuse:
                    DrawPiece(b, Bits, PlanePieces[swell > 0.5f && (int)(Age / 130) % 2 == 0 ? 1 : 0], middle + new Vector2(0f, -hop * 1.5f * Px), Fine(0.75f) * open, hop * Px);
                    break;
                default:
                    DrawPiece(b, Bits, PinPieces[leaf.Order.Look % PinPieces.Length], middle - new Vector2(0f, hop * 1.5f * Px), Fine(1.5f) * open, hop * Px);
                    break;
            }
            DrawUnder(b, id, I18n.Get(id switch { Table => "order.table", Send => "order.send", Refuse => "order.refuse", _ => "order.back" }), 60, open * (isReady ? 1f : 0.7f));
        }
    }

    // ------------------------------------------------------------------ words
    private (int, int, int, bool) _about = (-99, 0, 0, false);
    private (string First, string Second) _strip = (string.Empty, string.Empty);
    private double _stripSince;

    /// <summary>The paper at the foot: what is under the hand, or what has just happened.</summary>
    private void DrawStrip(SpriteBatch b)
    {
        if (IsLeaving)
            return;
        bool isSaying = Age - _saidAt < SayMs;
        if (_scene != Scene.None && !isSaying)
            return;
        var about = (isSaying ? -1000 : Over, _open?.Place ?? Nothing, _chosen, isSaying && _saidAt >= 0);
        if (about != _about || isSaying && _strip.First != _said)
        {
            _about = about;
            (string, string) now = isSaying ? (_said, string.Empty) : Read(Over);
            if (now != _strip)
                (_strip, _stripSince) = (now, Age);
        }
        if (_strip.First.Length > 0)
            Paper.DrawStrip(b, Px, width, height, _strip.First, _strip.Second, Age - _stripSince);
    }

    private (string First, string Second) Read(int id)
    {
        if (_open is { } open)
        {
            Order order = open.Order;
            string what = I18n.Get("order.piece." + order.Trade);
            switch (id)
            {
                case Table:
                    return (I18n.Get("order.table"), I18n.Get("order.table.tip"));
                case Send:
                    return (I18n.Get("order.send"), CanSend ? I18n.Get("order.send.tip") : Chosen is { } wrong ? order.Missing(wrong.Fit) : I18n.Get("order.send.none"));
                case Refuse:
                    return (I18n.Get("order.refuse"), I18n.Get("order.refuse.tip"));
                case Back:
                    return (I18n.Get("order.back"), string.Empty);
                case Purse:
                    return (I18n.Get("order.pay", new { gold = order.Pay }), OrderWishes.Gifts.ContainsKey(order.Who) ? I18n.Get("order.pay.gift") : string.Empty);
                case Which when Chosen is { } piece:
                    return (piece.Item.DisplayName, _pieces.Count > 1 ? I18n.Get("order.which") : piece.Fit.IsGood ? I18n.Get("order.send.person") : order.Missing(piece.Fit));
                case Which:
                    return (what, I18n.Get("order.send.none"));
                default:
                    int left = order.Until - OrderBook.Today;
                    return (what, left <= 0 ? I18n.Get("order.last") : I18n.Get("order.left", new { days = left.ToString(CultureInfo.InvariantCulture) }));
            }
        }

        switch (id)
        {
            case >= Note and < Note + OrderBook.Most when _leaves.Find(one => one.Place == id - Note) is { } leaf:
                return ($"{leaf.Order.Name}: {I18n.Get("order.piece." + leaf.Order.Trade)}", leaf.HasReady ? I18n.Get("order.ready") : leaf.Order.Until <= OrderBook.Today ? I18n.Get("order.last") : I18n.Get("order.read"));
            case Letterbox:
                return (I18n.Get("order.box"), _leaves.Exists(static leaf => leaf.HasReady) ? I18n.Get("order.ready") : I18n.Get("order.box.tip"));
            case Slate:
                return (I18n.Get("order.count", new { count = OrderBook.Count.ToString(CultureInfo.InvariantCulture) }), I18n.Get("order.count.tip"));
            case >= Hanging and < Hanging + OrderBook.Hung when id - Hanging < _line.Count:
                return (_line[id - Hanging].Name, I18n.Get("order.hung", new { name = _line[id - Hanging].Who }));
            case Nothing when _leaves.Count > 0:
                return (I18n.Get("order.about"), string.Empty);
            default:
                return (string.Empty, string.Empty);
        }
    }
}
