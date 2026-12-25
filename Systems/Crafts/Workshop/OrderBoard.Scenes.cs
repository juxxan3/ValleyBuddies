using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

// What follows an answer: the piece is wrapped, tied and stamped, and the letterbox swallows it; or the note is folded into
// a plane and flies out of the window. Everything has already been settled when it begins: a click only hurries it.
internal sealed partial class OrderBoard
{
    // the moments of the wrapping, in milliseconds
    private const double SheetAt = 120, DropAt = 420, LandsAt = 720, LeftAt = 860, RightAt = 990, BottomAt = 1130, TopAt = 1260, FoldMs = 190, ClosedAt = 1480, RibbonAt = 1520, BowAt = 1700, BowLandsAt = 1860,
        StampAt = 1980, StampLandsAt = 2110, PostmarkAt = 2400, FlightAt = 2720, SwallowAt = 3340, WrappedAt = 3760;

    private const double FoldedAt = 340, GoneAt = 1450;

    /// <summary>Where the paper has its folds: the piece goes in the middle.</summary>
    private const int FoldLeft = 23, FoldRight = 69, FoldTop = 14, FoldBottom = 51;

    private static readonly Rectangle KraftPiece = new(159, 225, 92, 66), ParcelPiece = new(401, 225, 48, 40), BowPiece = new(354, 309, 26, 17), StampPiece = new(131, 309, 22, 26), PostmarkPiece = new(475, 309, 26, 16);
    private static readonly Color Inside = new(238, 224, 206), Ribbon = new(186, 40, 56), RibbonLight = new(232, 92, 96), RibbonDark = new(112, 18, 38), PostInk = new(74, 62, 132);

    private Scene _scene;
    private double _sceneTime, _sceneBefore, _boxOpenUntil = -1;
    private bool _isHurried;
    private ShowPiece? _wrapped;
    private string _answer = string.Empty;

    // ------------------------------------------------------------------ the two answers
    private void Wrap()
    {
        if (_open is not { } leaf || Chosen is not { } chosen || _shown == null)
            return;
        if (!OrderPost.Send(leaf.Order, chosen.Item))
        {
            No(Send);
            return;
        }
        (_wrapped, _shown) = (_shown, null);
        _answer = I18n.Get("order.sent", new { name = leaf.Order.Name });
        Start(Scene.Wrapping);
        Game1.playSound("bigSelect");
    }

    private void LetGo()
    {
        if (_open is not { } leaf)
            return;
        OrderBook.Refuse(leaf.Order);
        _answer = I18n.Get("order.refused");
        Start(Scene.Away);
        Play(TradesBook.PageCue, "shwip", 0.3f);
    }

    private void Start(Scene scene)
    {
        (_scene, _sceneTime, _sceneBefore, _isHurried) = (scene, 0, 0, false);
        Over = Nothing;
        Connect();
    }

    // ------------------------------------------------------------------ the time
    /// <summary>How far something has gone that begins at a moment and lasts this long.</summary>
    private float Gone(double from, double lasts) => (float)Math.Clamp((_sceneTime - from) / lasts, 0, 1);

    private bool Passes(double moment) => _sceneBefore < moment && _sceneTime >= moment;

    /// <summary>How dark the board is behind it: the light is back when the answer leaves.</summary>
    private float SceneDark => 1f - Ease(_scene == Scene.Wrapping ? Gone(FlightAt, 560) : Gone(620, 640));

    /// <summary>The mouth of the letterbox.</summary>
    private Vector2 Slot => Spot(288f, 121f);

    private void UpdateScene(float past)
    {
        _sceneBefore = _sceneTime;
        _sceneTime += _isHurried ? past * 3f : past;
        if (_scene == Scene.Away)
        {
            if (Passes(150))
                Play(TradesBook.PageCue, "shwip", 0.6f, 0.8f);
            if (Passes(FoldedAt))
            {
                Game1.playSound("throw");
                Burst(Spot(114f, 65f), CloudBit.Dot, 8, 16f, new Color(255, 250, 236), 420);
            }
            if (_sceneTime >= GoneAt)
                EndScene();
            return;
        }

        Vector2 middle = Spot(142f, 74f);
        if (Passes(SheetAt))
            Play(TradesBook.PageCue, "shwip", -0.35f);
        if (Passes(LandsAt))
        {
            HandWork.Say("dwop", 700, 1f);
            Burst(middle + new Vector2(0f, 8f * Px), CloudBit.Dot, 8, 26f, new Color(214, 172, 122), 380);
        }
        if (Passes(LeftAt) || Passes(BottomAt))
            Play(TradesBook.PageCue, "shwip", 0.15f, 0.75f);
        if (Passes(RightAt) || Passes(TopAt))
            Play(TradesBook.PageCue, "shwip", 0.4f, 0.75f);
        if (Passes(ClosedAt))
            HandWork.Say("dwop", 1000, 0.8f);
        if (Passes(RibbonAt))
            HandWork.Say("shwip", 1500, 0.8f);
        if (Passes(BowLandsAt))
        {
            HandWork.Say("dwop", 1600, 1f);
            Burst(middle + new Vector2(-8f, -8f) * Px, CloudBit.Sparkle, 6, 14f, null, 420);
        }
        if (Passes(StampLandsAt))
            Game1.playSound("thudStep");
        if (Passes(PostmarkAt))
        {
            Game1.playSound("woodyHit");
            Burst(middle + new Vector2(4f, 3f) * Px, CloudBit.Dot, 6, 11f, PostInk, 340);
        }
        if (Passes(FlightAt))
            Game1.playSound("throw");
        if (Passes(SwallowAt))
        {
            _boxOpenUntil = Age + 900;
            HandWork.Say("gulp", null, 1f);
            Game1.playSound("give_gift");
            Burst(Slot - new Vector2(0f, 8f * Px), CloudBit.Heart, 7, 24f, null, 900);
        }
        if (_sceneTime >= WrappedAt)
            EndScene();
    }

    private void EndScene()
    {
        bool isSent = _scene == Scene.Wrapping;
        _scene = Scene.None;
        if (_open is { } leaf)
        {
            _leaves.Remove(leaf);
            leaf.Dispose();
        }
        _wrapped?.Dispose();
        _wrapped = null;
        if (isSent)
        {
            // its place on the string, with the others that made somebody happy
            ReadLine();
            _hungAt = Age;
            HandWork.Say("woodyStep", null, 0.8f);
        }
        LookInBag();
        Shut();
        Say(_answer);
    }

    // ------------------------------------------------------------------ drawing
    private void DrawScene(SpriteBatch b)
    {
        if (_open is not { } leaf)
            return;
        // the drawing goes out at one side
        float leave = Ease(Gone(0, 260));
        if (leave < 1f && _drawing is { } drawing)
        {
            Vector2 sheet = Spot(226f + leave * 110f, 6f);
            b.Draw(Bits, Whole(sheet), DrawingPiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            drawing.Draw(b, Whole(sheet + new Vector2(9f, 10f) * Px), Px);
        }
        if (_scene == Scene.Away)
        {
            DrawAway(b, leaf);
            return;
        }

        if (leave < 1f)
        {
            Bend(b, Vector2.Zero, 0f, 1f, new Vector2(-leave * (232f * Px + Left), 0f));
            DrawPaper(b, leaf.Order, CloudIcons.Love);
            Unbend(b);
        }
        Vector2 middle = Spot(142f, 74f);
        if (_sceneTime < ClosedAt)
            DrawKraft(b, middle);
        else if (_sceneTime < SwallowAt)
            DrawParcel(b, middle, leaf.Order.Who);
    }

    /// <summary>The note is folded, and is a plane that loops in the air before it goes.</summary>
    private void DrawAway(SpriteBatch b, Leaf leaf)
    {
        float fold = Gone(0, FoldedAt);
        if (fold < 1f)
        {
            Vector2 middle = Spot(114f, 65f);
            Bend(b, middle, -0.5f * fold * fold, 1f - 0.84f * Ease(fold), middle);
            DrawPaper(b, leaf.Order, CloudIcons.Sad);
            Unbend(b);
            return;
        }
        float u = Gone(FoldedAt, GoneAt - FoldedAt);
        Vector2 at = Way(u), next = Way(u + 0.012f);
        bool isUp = (int)(_sceneTime / 110) % 2 == 0;
        // one of the two pictures looks a little more upwards than the other
        DrawPiece(b, Bits, PlanePieces[isUp ? 0 : 1], at, Px * (2f - 0.7f * u), 2f * Px, MathF.Atan2(next.Y - at.Y, next.X - at.X) + (isUp ? 0.5f : 0.08f));

        Vector2 Way(float t)
        {
            float loop = Math.Clamp((t - 0.24f) / 0.42f, 0f, 1f) * MathF.Tau;
            return Spot(MathHelper.Lerp(114f, 356f, t) + MathF.Sin(loop) * 26f, 65f + MathF.Sin(t * MathF.PI) * 26f - 128f * t * t * t + (MathF.Cos(loop) - 1f) * 26f);
        }
    }

    /// <summary>The wrapping paper, open under the piece, that closes over it side by side.</summary>
    private void DrawKraft(SpriteBatch b, Vector2 middle)
    {
        float come = Gone(SheetAt, 280), below = (1f - come) * (1f - come) * (1f - come);
        if (come <= 0f)
            return;
        double landed = _sceneTime - LandsAt;
        float give = landed is >= 0 and < 260 ? MathF.Sin((float)landed / 260f * MathF.PI) * 1.2f : 0f;
        Vector2 corner = Whole(middle + new Vector2(-46f, -32.5f + below * 150f + give) * Px);
        float left = Gone(LeftAt, FoldMs), right = Gone(RightAt, FoldMs), bottom = Gone(BottomAt, FoldMs), top = Gone(TopAt, FoldMs);
        const int wide = FoldRight - FoldLeft, tall = FoldBottom - FoldTop;

        // first every shadow, so that none falls on the paper itself
        for (int pass = 0; pass < 2; pass++)
        {
            bool isShadow = pass == 0;
            Part(FoldLeft, FoldTop, wide, tall, 1f, 1f, 0, 0, false);
            if (left < 0.5f)
                Part(0, 0, FoldLeft, KraftPiece.Height, MathF.Cos(left * MathF.PI), 1f, FoldLeft, 0, false);
            if (right < 0.5f)
                Part(FoldRight, 0, KraftPiece.Width - FoldRight, KraftPiece.Height, MathF.Cos(right * MathF.PI), 1f, 0, 0, false);
            if (bottom < 0.5f)
                Part(FoldLeft, FoldBottom, wide, KraftPiece.Height - FoldBottom, 1f, MathF.Cos(bottom * MathF.PI), 0, 0, false);
            if (top < 0.5f)
                Part(FoldLeft, 0, wide, FoldTop, 1f, MathF.Cos(top * MathF.PI), 0, FoldTop, false);

            void Part(int x, int y, int w, int h, float across, float down, int fromLeft, int fromTop, bool isBack)
                => b.Draw(Bits, corner + new Vector2(x + fromLeft, y + fromTop) * Px + (isShadow ? new Vector2(2f, 3f) * Px : Vector2.Zero), new Rectangle(KraftPiece.X + x, KraftPiece.Y + y, w, h),
                    isShadow ? Color.Black * 0.3f : isBack ? Inside : Color.White, 0f, new Vector2(fromLeft, fromTop), new Vector2(across, down) * Px, SpriteEffects.None, 1f);
        }

        // the piece falls from the light
        float fall = Gone(DropAt, LandsAt - DropAt);
        if (fall > 0f && _wrapped is { } piece)
        {
            float high = 1f - fall * fall, size = Px * (1f + 0.6f * high);
            Vector2 center = new Vector2(piece.Wide / 2f - piece.Filled.Center.X, piece.Tall / 2f - piece.Filled.Center.Y) * size, at = middle + new Vector2(0f, give * Px);
            piece.Draw(b, at + center + new Vector2(Px, 1.5f * Px) * (1f + 5f * high), size, Color.Black * (0.34f * (1f - 0.6f * high)));
            piece.Draw(b, at + center - new Vector2(0f, high * 84f * Px), size, Color.White);
        }

        // what has already been folded over it: the other side of the same paper
        if (left > 0.5f)
            Back(0, 0, FoldLeft, KraftPiece.Height, -MathF.Cos(left * MathF.PI), 1f, SpriteEffects.FlipHorizontally, FoldLeft, 0, 0f, 0f);
        if (right > 0.5f)
            Back(FoldRight, 0, KraftPiece.Width - FoldRight, KraftPiece.Height, -MathF.Cos(right * MathF.PI), 1f, SpriteEffects.FlipHorizontally, FoldRight, 0, KraftPiece.Width - FoldRight, 0f);
        if (bottom > 0.5f)
            Back(FoldLeft, FoldBottom, wide, KraftPiece.Height - FoldBottom, 1f, -MathF.Cos(bottom * MathF.PI), SpriteEffects.FlipVertically, FoldLeft, FoldBottom, 0f, KraftPiece.Height - FoldBottom);
        if (top > 0.5f)
            Back(FoldLeft, 0, wide, FoldTop, 1f, -MathF.Cos(top * MathF.PI), SpriteEffects.FlipVertically, FoldLeft, FoldTop, 0f, 0f);

        void Back(int x, int y, int w, int h, float across, float down, SpriteEffects flip, int atX, int atY, float fromLeft, float fromTop)
        {
            // the sides lose their ends when the top and the bottom are closed over them
            if (w < wide)
            {
                int start = top > 0f ? FoldTop : 0, end = bottom > 0f ? FoldBottom : KraftPiece.Height;
                (y, h, atY) = (start, end - start, start);
            }
            var source = new Rectangle(KraftPiece.X + x, KraftPiece.Y + y, w, h);
            Vector2 at = corner + new Vector2(atX, atY) * Px, from = new(fromLeft, fromTop), size = new Vector2(across, down) * Px;
            b.Draw(Bits, at + new Vector2(Px, 1.5f * Px), source, Color.Black * 0.22f, 0f, from, size, flip, 1f);
            b.Draw(Bits, at, source, Inside, 0f, from, size, flip, 1f);
        }
    }

    /// <summary>Tied with a ribbon, with their face on the stamp, it flies to the letterbox.</summary>
    private void DrawParcel(SpriteBatch b, Vector2 middle, string who)
    {
        float pop = Gone(ClosedAt, 170), go = Gone(FlightAt, SwallowAt - FlightAt), swing = MathF.Sin(go * MathF.PI);
        Vector2 to = Vector2.Lerp(middle, Slot, go * go * (1.6f - 0.6f * go)) - new Vector2(0f, swing * 40f * Px);
        // each knock pushes it down a little
        to.Y += (Knock(StampLandsAt) + Knock(PostmarkAt)) * 1.6f * Px;
        float size = go > 0f ? 1f - 0.66f * go * go : 1f + 0.12f * MathF.Sin(pop * MathF.PI), turn = go > 0f ? 0.5f * swing * (1f - go) + 0.1f * go : Knock(PostmarkAt) * -0.03f;

        Bend(b, middle, turn, size, to);
        Vector2 corner = Whole(middle - new Vector2(24f, 20f) * Px);
        b.Draw(Bits, corner + new Vector2(2f + 4f * swing, 3f + 7f * swing) * Px, ParcelPiece, Color.Black * (0.34f - 0.16f * swing), 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Bits, corner, ParcelPiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);

        // the ribbon goes from the knot to the four edges
        float tie = Ease(Gone(RibbonAt, 190));
        if (tie > 0f)
        {
            const int x = 15, y = 13;
            int up = (int)(y * tie), down = (int)((40 - y) * tie), before = (int)(x * tie), after = (int)((48 - x) * tie);
            Band(x - 2, y - up, 5, up + down, isTall: true);
            Band(x - before, y - 2, before + after, 5, isTall: false);
        }
        float drop = Gone(BowAt, BowLandsAt - BowAt);
        if (drop > 0f)
            DrawPiece(b, Bits, BowPiece, corner + new Vector2(15.5f, 13f - (1f - drop * drop) * 60f) * Px, Px, Px * (0.5f + 3f * (1f - drop)));

        float stamp = Gone(StampAt, StampLandsAt - StampAt);
        if (stamp > 0f)
        {
            float large = Px * (2.2f - 1.2f * stamp * stamp);
            Vector2 at = corner + new Vector2(35f, 24.5f) * Px;
            var half = new Vector2(11f, 13f);
            b.Draw(Bits, at + new Vector2(0.5f, 1f) * large, StampPiece, Color.Black * (0.3f * stamp), 0.07f, half, large, SpriteEffects.None, 1f);
            b.Draw(Bits, at, StampPiece, Color.White * Math.Min(1f, stamp * 2f), 0.07f, half, large, SpriteEffects.None, 1f);
            if (FaceOf(who) is { } portrait)
            {
                // their face, in the hole of the stamp: it is taller than it is wide
                Rectangle face = CloudMedallion.FaceOf(portrait, CloudIcons.Happy);
                var narrow = new Rectangle(face.X + face.Width / 10, face.Y, face.Width * 8 / 10, face.Height);
                b.Draw(portrait, at, narrow, Color.White * Math.Min(1f, stamp * 2f), 0.07f, new Vector2(narrow.Width / 2f, narrow.Height / 2f), new Vector2(16f / narrow.Width, 20f / narrow.Height) * large, SpriteEffects.None, 1f);
            }
        }
        if (_sceneTime >= PostmarkAt)
            b.Draw(Bits, corner + new Vector2(27f, 17f) * Px, PostmarkPiece, Color.White * 0.9f, -0.2f, new Vector2(13f, 8f), Px, SpriteEffects.None, 1f);
        Unbend(b);

        float Knock(double when) => _sceneTime >= when ? MathF.Exp(-(float)(_sceneTime - when) / 70f) : 0f;

        void Band(int x, int y, int w, int h, bool isTall)
        {
            if (w <= 0 || h <= 0)
                return;
            Fill(x, y, w, h, RibbonDark);
            if (isTall)
            {
                Fill(x + 1, y, w - 2, h, Ribbon);
                Fill(x + 1, y, 1, h, RibbonLight);
            }
            else
            {
                Fill(x, y + 1, w, h - 2, Ribbon);
                Fill(x, y + 1, w, 1, RibbonLight);
            }
        }

        void Fill(int x, int y, int w, int h, Color tone) => b.Draw(Game1.staminaRect, new Rectangle((int)corner.X + x * Px, (int)corner.Y + y * Px, w * Px, h * Px), tone);
    }
}
