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

// How the book looks: its two pages, the tabs and the page that turns.
internal sealed partial class TradesBook
{
    internal const string BitsAsset = "assets/workshop/book_bits.png";
    private const string PaintingAsset = "assets/workshop/book.png";

    private static readonly Rectangle EmblemPiece = new(1, 78, 100, 74), CardPiece = new(122, 14, 92, 62), RulerOffPiece = new(103, 78, 100, 9), RulerOnPiece = new(1, 154, 100, 9),
        LockPiece = new(122, 154, 7, 8), BeforePiece = new(131, 154, 10, 11), AfterPiece = new(143, 154, 10, 11), ThreadPiece = new(1, 173, 60, 7),
        SealPiece = new(156, 76, 18, 18), PlaquePiece = new(110, 52, 94, 20), ClosePiece = new(337, 494, 12, 12);

    private static readonly Rectangle[] TapePieces = { new(155, 154, 24, 9), new(181, 154, 24, 9) };

    /// <summary>The two blank pages inside the painting.</summary>
    private static readonly Rectangle LeftPaper = new(102, 50, 138, 157), RightPaper = new(240, 50, 138, 157);

    /// <summary>The spine of the book, in squares.</summary>
    private const float Spine = 160f;

    private static readonly Color Heading = new(255, 214, 122), HeadingEdge = new(112, 30, 40), Carved = new(255, 244, 214), CarvedEdge = new(86, 34, 22), Outline = new(74, 40, 46);

    /// <summary>What each recipe is painted with in its page, one after another.</summary>
    private static readonly Color[] Fillings =
    {
        new(222, 74, 62), new(246, 188, 72), new(122, 176, 82), new(166, 92, 172), new(238, 138, 62), new(236, 128, 150), new(150, 96, 60), new(232, 206, 120),
    };

    private static Texture2D Bits => WardrobeModule.Art(BitsAsset);

    private static Rectangle TabPiece(int page) => new(1 + page * 20, 1, 18, 11);

    private static Rectangle IconPiece(int page) => page == Home ? new Rectangle(241, 1, 9, 9) : new Rectangle(1 + (page - 1) * 11, 14, 9, 9);

    /// <summary>The little picture of a trade in the sheet of the book, for whoever needs it outside.</summary>
    internal static Rectangle IconOf(string trade) => IconPiece(Math.Max(0, Array.IndexOf(Trades, trade)));

    /// <summary>Whole pixels of the window for each dot of a small picture, so that all its dots are the same size.</summary>
    private int Fine(float size) => Math.Max(1, (int)(Px * size + 0.01f));

    public override void draw(SpriteBatch b)
    {
        DrawPainting(b, WardrobeModule.Art(PaintingAsset));
        DrawTabs(b);
        Leaf now = Of(_page);
        float turn = Turning;
        if (turn >= 1f)
        {
            DrawLeft(b, now);
            DrawRight(b, now);
        }
        else
        {
            Leaf before = Of(_pageBefore);
            bool isForward = _page > _pageBefore;
            DrawLeft(b, isForward ? before : now);
            DrawRight(b, isForward ? now : before);
            DrawTurning(b, before, now, isForward, Ease(turn));
        }

        Rectangle close = BoxOf(Close);
        DrawPiece(b, Game1.mouseCursors, ClosePiece, close.Center.ToVector2(), Px * (0.95f + 0.16f * SwellOf(Close)));
        if (Over != Nothing && !IsLeaving && turn >= 1f)
        {
            (string first, string second) = Read(Over);
            if (first.Length > 0)
                Paper.DrawStrip(b, Px, width, height, first, second, Age - _overSince);
        }
        DrawSparks(b);
        DrawDark(b);
        drawMouse(b, ignore_transparency: true);
    }

    // ------------------------------------------------------------------ the page that turns
    /// <summary>
    /// A leaf goes around the spine like a real one: its far edge comes nearer to the eye while it is up, so it is larger
    /// there. On one of its faces it has the page that goes away, and on the other the one that comes.
    /// </summary>
    private void DrawTurning(SpriteBatch b, Leaf before, Leaf now, bool isForward, float t)
    {
        float angle = MathF.PI * (isForward ? t : 1f - t), up = MathF.Sin(angle), across = MathF.Cos(angle);
        bool isRight = across > 0f;

        // its shadow, on the page that is under it
        float spine = Spot(Spine, 0f).X, reach = 138f * Px * MathF.Abs(across) * (1f + up * 0.16f) + 6f * Px * up;
        Rectangle pages = Box(22, 10, 276, 157);
        for (int i = 0; i < 6; i++)
        {
            float wide = Math.Min(138f * Px, reach * (1f - i * 0.05f));
            b.Draw(Game1.staminaRect, new Rectangle((int)(isRight ? spine : spine - wide), pages.Y, (int)wide, pages.Height), Dark * (0.05f * up));
        }

        // seen from above, from the middle of the window
        float high = 138f * Px * 4.4f, c = isRight ? across : -across, n = (isRight ? up : -up) / high, eyeX = width / 2f, eyeY = height / 2f;
        Matrix leaning = Matrix.Identity;
        leaning.M11 = c - eyeX * n;
        leaning.M12 = -eyeY * n;
        leaning.M14 = -n;
        leaning.M33 = 0f;
        leaning.M41 = spine * (1f - leaning.M11);
        leaning.M42 = spine * eyeY * n;
        leaning.M44 = 1f + spine * n;

        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null, null, leaning);
        Rectangle page = isRight ? Box(160, 10, 138, 157) : Box(22, 10, 138, 157);
        b.Draw(WardrobeModule.Art(PaintingAsset), page, isRight ? RightPaper : LeftPaper, Color.White);
        Leaf face = isRight == isForward ? before : now;
        if (isRight)
            DrawRight(b, face);
        else
            DrawLeft(b, face);
        // the light stays behind while it is up
        b.Draw(Game1.staminaRect, page, Dark * (0.30f * up * (isRight ? 0.7f : 1f)));
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
    }

    // ------------------------------------------------------------------ the tabs
    private void DrawTabs(SpriteBatch b)
    {
        for (int i = 0; i < Pages; i++)
        {
            bool isHere = i == _page;
            float swell = SwellOf(Tab + i), pull = (isHere ? 3f : 0f) + swell * 1.6f;
            Vector2 at = Whole(Spot(297f + pull, 17.5f + i * 12f) + new Vector2(ShakeOf(Tab + i), 0f));
            b.Draw(Bits, at + new Vector2(Px, Px), TabPiece(i), Color.Black * 0.28f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            b.Draw(Bits, at, TabPiece(i), isHere ? Color.White : Color.Lerp(new Color(206, 196, 200), Color.White, swell), 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            b.Draw(Bits, at + new Vector2(5f * Px, Px), IconPiece(i), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        }
    }

    // ------------------------------------------------------------------ the left page
    private void DrawLeft(SpriteBatch b, Leaf leaf)
    {
        DrawHeading(b, leaf.Name, LeftMiddle, 25.5f, 112);
        if (leaf.Number == Home)
        {
            float breath = 1f + 0.012f * MathF.Sin((float)Age * 0.0016f);
            b.Draw(Bits, Spot(LeftMiddle, 73f), EmblemPiece, Color.White, 0f, new Vector2(50f, 37f), new Vector2(Px, Px * breath), SpriteEffects.None, 1f);
            Write(b, I18n.Get("tradebook.owner", new { name = Game1.player.displayName }), LeftMiddle, 119f, 118, PaperSign.Ink);
            Write(b, I18n.Get("tradebook.total", new { count = leaf.Made }), LeftMiddle, 131f, 118, PaperSign.Pale);
            Write(b, I18n.Get("crafts.book.masterpieces", new { count = leaf.Masters }).TrimEnd('.'), LeftMiddle, 141f, 118, PaperSign.Pale);
            Write(b, I18n.Get("tradebook.designs", new { count = CraftsModule.Registry?.Count ?? 0 }), LeftMiddle, 151f, 118, PaperSign.Pale);
            return;
        }

        DrawHands(b, leaf);
        DrawPhoto(b, leaf);
        bool hasLast = leaf.LastDesign != null;
        Write(b, I18n.Get(leaf.Number == Kitchen ? "tradebook.dish" : hasLast ? "tradebook.last" : "tradebook.last.none"), LeftMiddle, 116f, 118, PaperSign.Pale);
        DrawRuler(b, leaf);
        int left = CraftsModule.LeftToNext(leaf.Made);
        Write(b, left > 0 ? I18n.Get("crafts.book.next", new { left }) : I18n.Get("crafts.book.master"), LeftMiddle, 138f, 122, PaperSign.Ink);

        // how many there are, and the seals of the masterpieces
        CloudText made = Words(I18n.Get("tradebook.made", new { count = leaf.Made }), 70);
        int seals = Math.Min(3, leaf.Masters);
        float wide = made.Width + (seals > 0 ? (seals * 13f + 8f) * Px : 0f), at = Spot(LeftMiddle + 4f, 0f).X - wide / 2f;
        made.Draw(b, new Vector2(at + made.Width / 2f, Spot(0f, 152f).Y), PaperSign.Pale);
        Texture2D bench = WardrobeModule.Art(WorkTable.BitsAsset);
        for (int i = 0; i < seals; i++)
            DrawPiece(b, bench, SealPiece, new Vector2(at + made.Width + (11f + i * 13f) * Px, Spot(0f, 152f).Y), Fine(0.75f));
    }

    /// <summary>What kind of hands they are by now, and the stars that say it.</summary>
    private void DrawHands(SpriteBatch b, Leaf leaf)
    {
        CloudText name = Words(I18n.Get("tradebook.hands." + leaf.Level), 78);
        float star = Fine(0.75f), stars = (5f * 10f - 1f) * star, gap = 4f * Px, at = Spot(LeftMiddle, 0f).X - (stars + gap + name.Width) / 2f, y = Spot(0f, 40f).Y;
        name.Draw(b, new Vector2(at + name.Width / 2f, y), PaperSign.Ink);
        DrawStars(b, new Vector2(at + name.Width + gap, y), star, leaf.Level, 1f);
    }

    /// <summary>The five stars of a trade in a row, from their left end.</summary>
    private void DrawStars(SpriteBatch b, Vector2 from, float star, int level, float strength)
    {
        for (int i = 0; i < CraftsModule.MaxLevel; i++)
        {
            float beat = i == level - 1 ? 1f + 0.07f * MathF.Sin((float)Age * 0.006f) : 1f;
            b.Draw(ShopArt.Bits, Whole(from + new Vector2((i * 10f + 4.5f) * star, 0f)), i < level ? ShopArt.StarOn : ShopArt.StarOff, Color.White * strength, 0f, new Vector2(4.5f), star * beat, SpriteEffects.None, 1f);
        }
    }

    /// <summary>The photo of the last piece, held with two strips of cloth tape.</summary>
    private void DrawPhoto(SpriteBatch b, Leaf leaf)
    {
        float swell = SwellOf(Photo), breath = MathF.Sin((float)Age * 0.0021f);
        Vector2 middle = Spot(LeftMiddle, 80f) + new Vector2(ShakeOf(Photo), 0f), inside = middle - new Vector2(0f, swell * Px);
        DrawPiece(b, Bits, CardPiece, middle, Px, swell * 2f * Px);
        if (leaf.Number == Kitchen)
        {
            // the last recipe that was learned, just out of the pot
            Texture2D dishes = Game1.content.Load<Texture2D>(CraftCooking.TextureName);
            float size = Fine(2.75f);
            b.Draw(Game1.staminaRect, new Rectangle((int)(inside.X - 5.5f * size), (int)(inside.Y + 7f * size), (int)(11f * size), (int)size), Color.Black * 0.22f);
            DrawDish(b, dishes, leaf.Open, inside + new Vector2(0f, 2f * Px), size, false);
            for (int i = 0; i < 3; i++)
            {
                float rise = (float)((Age / 2600.0 + i / 3.0) % 1.0);
                Rectangle steam = WorkArt.Steam[(int)(rise * 3.99f)];
                b.Draw(WorkArt.Sheet, inside + new Vector2((i - 1) * 7f * Px + MathF.Sin(rise * 5f + i) * 2f * Px, (-10f - rise * 16f) * Px), steam, Color.White * (0.5f * MathF.Sin(rise * MathF.PI)), 0f, new Vector2(steam.Width / 2f, steam.Height / 2f), Px * 0.8f, SpriteEffects.None, 1f);
            }
        }
        else if (leaf.Last is { } last)
        {
            // as large as it fits, dot by dot
            float size = Fine(Math.Min(4f, Math.Min(72f / Math.Max(1, last.Filled.Width), 46f / Math.Max(1, last.Filled.Height))));
            Vector2 off = new Vector2(last.Filled.Center.X - last.Wide / 2f, last.Filled.Center.Y - last.Tall / 2f) * size;
            float tilt = swell * 0.05f * MathF.Sin((float)Age * 0.005f);
            if (leaf.LastDesign == null)
            {
                last.Draw(b, inside - off, size, new Color(20, 40, 34) * 0.28f, tilt);
            }
            else
            {
                last.Draw(b, inside - off + new Vector2(Px, 1.5f * Px), size, Color.Black * 0.28f, tilt);
                last.Draw(b, inside - off + new Vector2(0f, breath * 0.4f * Px), size, Color.White, tilt, swell);
            }
        }
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            b.Draw(Bits, middle + new Vector2(side * 41f * Px, (-28f - swell) * Px), TapePieces[i], Color.White * 0.94f, side * 0.62f, new Vector2(12f, 4.5f), Px * 0.9f, SpriteEffects.None, 1f);
        }
    }

    /// <summary>The tape that measures the way to the last level: a star for each level, and what is done in gold.</summary>
    private void DrawRuler(SpriteBatch b, Leaf leaf)
    {
        Vector2 at = Whole(Spot(40f, 122.5f) + new Vector2(ShakeOf(Measure), 0f));
        int most = CraftsModule.PiecesFor(CraftsModule.MaxLevel);
        double since = _pageBefore != Nothing ? 0 : Age - Math.Max(_turnSince + TurnMs, 0);
        float done = Math.Clamp(leaf.Made / (float)most, 0f, 1f) * Ease((float)Math.Clamp(since / 700, 0, 1));
        int gold = done >= 1f ? 100 : (int)MathF.Round(done * 96f);
        b.Draw(Bits, at + new Vector2(Px * 0.5f, Px), RulerOffPiece, Color.Black * 0.22f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Bits, at, RulerOffPiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (gold > 0)
            b.Draw(Bits, at, new Rectangle(RulerOnPiece.X, RulerOnPiece.Y, gold, RulerOnPiece.Height), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        float star = Fine(0.75f);
        for (int level = 2; level <= CraftsModule.MaxLevel; level++)
        {
            float place = CraftsModule.PiecesFor(level) / (float)most * 96f;
            bool isWon = done * 96f >= place - 0.5f, isNext = level == leaf.Level + 1;
            float beat = isNext ? 1f + 0.10f * MathF.Sin((float)Age * 0.005f) : 1f;
            b.Draw(ShopArt.Bits, Whole(at + new Vector2(place * Px, 4.5f * Px)), isWon ? ShopArt.StarOn : ShopArt.StarOff, Color.White, 0f, new Vector2(4.5f), star * beat, SpriteEffects.None, 1f);
        }
    }

    // ------------------------------------------------------------------ the right page
    private void DrawRight(SpriteBatch b, Leaf leaf)
    {
        if (leaf.Number == Home)
        {
            DrawIndex(b);
            DrawArrows(b, leaf);
            return;
        }
        Write(b, I18n.Get(leaf.Number == Kitchen ? "tradebook.recipes" : "tradebook.cuts"), RightMiddle, 20.5f, 118, PaperSign.Ink);
        DrawThread(b, 27f);
        DrawCuts(b, leaf);

        int bottom = CutsBottom(leaf);
        if (leaf.Number == Kitchen)
        {
            int risk = (int)Math.Round(CraftCooking.BurnChance(leaf.Level) * 100);
            DrawThread(b, bottom + 10f);
            Write(b, I18n.Get("tradebook.kitchen.tip"), RightMiddle, bottom + 27f, 112, PaperSign.Pale);
            Write(b, I18n.Get("crafts.cook.risk", new { percent = risk }), RightMiddle, bottom + 45f, 118, HeadingEdge);
        }
        else
        {
            Write(b, I18n.Get(leaf.Works.Count > 0 ? "tradebook.works" : "tradebook.works.none"), RightMiddle, leaf.Works.Count > 0 ? bottom + 7.5f : (bottom + WorksBottom) / 2f, 112, leaf.Works.Count > 0 ? PaperSign.Ink : PaperSign.Pale);
            DrawWorks(b, leaf);
        }
        DrawPlaque(b, leaf);
        DrawArrows(b, leaf);
    }

    private void DrawThread(SpriteBatch b, float y)
        => b.Draw(Bits, Whole(Spot(RightMiddle, y)), ThreadPiece, Color.White * 0.9f, 0f, new Vector2(30f, 3.5f), Px, SpriteEffects.None, 1f);

    /// <summary>The first page: a line for each trade, with its stars.</summary>
    private void DrawIndex(SpriteBatch b)
    {
        Write(b, I18n.Get("tradebook.index"), RightMiddle, 20.5f, 118, PaperSign.Ink);
        DrawThread(b, 27f);
        float star = Fine(0.66f), stars = (5f * 10f - 1f) * star;
        for (int i = 1; i < Pages; i++)
        {
            Rectangle row = Box(168, RowTop + (i - 1) * RowTall, 122, RowTall);
            float swell = SwellOf(Row + i), middle = row.Y + row.Height / 2f, from = row.Right - 2f * Px - stars;
            // what is pointed at is marked with a soft yellow, as one does in a book
            if (swell > 0.01f)
                b.Draw(Game1.staminaRect, new Rectangle(row.X, row.Y, (int)(row.Width * swell), row.Height), new Color(255, 208, 74) * 0.36f);
            b.Draw(Bits, Whole(new Vector2(row.X + 7f * Px, middle)), IconPiece(i), Color.White, 0f, new Vector2(4.5f), Px * (1f + 0.12f * swell), SpriteEffects.None, 1f);
            CloudText name = Words(I18n.Get($"crafts.{Trades[i]}.trade"), 400);
            float room = from - 3f * Px - (row.X + 14f * Px), left = row.X + 14f * Px;
            name.Draw(b, new Vector2(left + name.Width / 2f, middle), PaperSign.Ink);
            int level = CraftsModule.LevelFor(CraftsModule.MadeByKey(Game1.player, Trades[i]));
            // a long name takes the place of the empty stars
            if (name.Width <= room)
            {
                for (float dot = MathF.Ceiling((left + name.Width + 2f * Px) / (3f * Px)) * 3f * Px; dot < from - 2f * Px; dot += 3f * Px)
                    b.Draw(Game1.staminaRect, new Rectangle((int)dot, (int)(middle + 2f * Px), Math.Max(1, Px / 2), Math.Max(1, Px / 2)), PaperSign.Pale * 0.5f);
                DrawStars(b, new Vector2(from, middle), star, level, 1f);
            }
            else
            {
                float narrow = Math.Min(star, (row.Right - Px - left - name.Width - 2f * Px) / 49f);
                if (narrow >= 1f)
                    DrawStars(b, new Vector2(row.Right - Px - 49f * MathF.Floor(narrow), middle), MathF.Floor(narrow), level, 1f);
            }
        }
    }

    private void DrawCuts(SpriteBatch b, Leaf leaf)
    {
        (int columns, int wide, int tall, float size) = GridOf(Trades[leaf.Number]);
        float fine = Fine(size);
        Texture2D? dishes = leaf.Number == Kitchen ? Game1.content.Load<Texture2D>(CraftCooking.TextureName) : null;
        for (int i = 0; i < leaf.CutCount; i++)
        {
            float swell = leaf.Number == _page ? SwellOf(Cut + i) : 0f;
            Vector2 middle = Spot(RightMiddle - columns * wide / 2 + (i % columns + 0.5f) * wide, CutsTop + (i / columns + 0.5f) * tall) + new Vector2(ShakeOf(Cut + i), -swell * Px);
            bool isOpen = i < leaf.Open;
            if (dishes != null)
            {
                DrawDish(b, dishes, i + 1, middle, fine, !isOpen, swell);
            }
            else if (i < leaf.Cuts.Count)
            {
                ShowPiece cut = leaf.Cuts[i];
                Vector2 off = new Vector2(cut.Filled.Center.X - cut.Wide / 2f, cut.Filled.Center.Y - cut.Tall / 2f) * fine;
                float turn = swell * 0.10f * MathF.Sin((float)Age * 0.007f + i);
                if (isOpen)
                {
                    cut.Draw(b, middle - off + new Vector2(Px * 0.5f, Px * (1f + swell)), fine, Color.Black * 0.25f, turn);
                    b.Draw(cut.Rim, middle - off, null, Color.Lerp(Outline, new Color(214, 120, 30), swell), turn, new Vector2(cut.Wide / 2f + 1f, cut.Tall / 2f + 1f), fine, SpriteEffects.None, 1f);
                    cut.Draw(b, middle - off, fine, Color.White, turn);
                }
                else
                {
                    cut.Draw(b, middle - off, fine, new Color(96, 62, 48) * 0.30f, turn);
                }
            }
            if (!isOpen)
                b.Draw(Bits, Whole(middle + new Vector2(0f, Px)), LockPiece, Color.White, 0f, new Vector2(3.5f, 4f), Px * (0.9f + 0.2f * swell), SpriteEffects.None, 1f);
        }
    }

    /// <summary>A recipe on its plate, by its middle.</summary>
    private static void DrawDish(SpriteBatch b, Texture2D dishes, int type, Vector2 middle, float size, bool isClosed, float swell = 0f)
    {
        int sprite = CraftCooking.SpriteOf(type, (type * 5 + type / 7) % CraftCooking.PlateCount, 0);
        var origin = new Vector2(8f, 8f);
        float grown = size * (1f + 0.14f * swell);
        if (isClosed)
        {
            b.Draw(dishes, middle, CraftCooking.SourceOf(sprite), new Color(96, 62, 48) * 0.30f, 0f, origin, grown, SpriteEffects.None, 1f);
            return;
        }
        b.Draw(dishes, middle + new Vector2(size * 0.5f, size), CraftCooking.SourceOf(sprite), Color.Black * 0.25f, 0f, origin, grown, SpriteEffects.None, 1f);
        b.Draw(dishes, middle, CraftCooking.SourceOf(sprite), Color.White, 0f, origin, grown, SpriteEffects.None, 1f);
        b.Draw(dishes, middle, CraftCooking.SourceOf(sprite + 1), Fillings[(type * 3 + type / 5) % Fillings.Length], 0f, origin, grown, SpriteEffects.None, 1f);
    }

    /// <summary>Your last pieces, with the star of the fine ones.</summary>
    private void DrawWorks(SpriteBatch b, Leaf leaf)
    {
        if (leaf.Number != _page && _pageBefore != leaf.Number)
            return;
        // all of them at the same size, the one that lets the largest fit
        float fine = 2f * Px;
        for (int i = 0; i < leaf.Works.Count; i++)
        {
            Rectangle room = WorkBox(leaf, i), filled = leaf.Works[i].Piece.Filled;
            fine = Math.Min(fine, Math.Min((room.Width - 3f * Px) / Math.Max(1, filled.Width), (room.Height - 4f * Px) / Math.Max(1, filled.Height)));
        }
        fine = Math.Max(1f, MathF.Floor(fine));
        for (int i = 0; i < leaf.Works.Count; i++)
        {
            (ShowPiece piece, CraftDesign design) = leaf.Works[i];
            Rectangle box = WorkBox(leaf, i);
            float swell = leaf.Number == _page ? SwellOf(Work + i) : 0f, turn = swell * 0.08f * MathF.Sin((float)Age * 0.006f + i), size = fine;
            Vector2 middle = box.Center.ToVector2() - new Vector2(0f, swell * 1.5f * Px);
            Vector2 off = new Vector2(piece.Filled.Center.X - piece.Wide / 2f, piece.Filled.Center.Y - piece.Tall / 2f) * size;
            piece.Draw(b, middle - off + new Vector2(Px * 0.5f, Px * (1f + swell * 1.5f)), size, Color.Black * 0.25f, turn);
            piece.Draw(b, middle - off, size, Color.White, turn, swell);
            if (design.Quality > 0)
            {
                Rectangle star = design.Quality switch { 1 => new Rectangle(338, 400, 8, 8), 2 => new Rectangle(346, 400, 8, 8), _ => new Rectangle(346, 392, 8, 8) };
                float shine = design.Quality == CraftDesign.MasterQuality ? 1f + 0.12f * MathF.Sin((float)Age * 0.005f) : 1f;
                b.Draw(Game1.mouseCursors, Whole(middle + new Vector2(-piece.Filled.Width / 2f, piece.Filled.Height / 2f) * size), star, Color.White, 0f, new Vector2(4f), Fine(0.75f) * shine, SpriteEffects.None, 1f);
            }
        }
    }

    /// <summary>The wooden sign that takes you to the table.</summary>
    private void DrawPlaque(SpriteBatch b, Leaf leaf)
    {
        float swell = SwellOf(Table);
        Vector2 middle = Whole(Spot(RightMiddle, 149f) + new Vector2(ShakeOf(Table), 0f)), face = middle - new Vector2(0f, swell * Px * 0.5f);
        DrawPiece(b, WardrobeModule.Art(WorkTable.BitsAsset), PlaquePiece, middle, Px, swell * Px);
        string words = I18n.Get(leaf.Number == Kitchen ? "tradebook.kitchen" : "tradebook.table");
        float size = SizeOf(words, 0.95f, 64, 14), letters = DuoInk.Letters(null, words, 0, 0, size, Carved, CarvedEdge), wide = letters + 14f * Px, left = face.X - wide / 2f;
        b.Draw(Bits, Whole(new Vector2(left + 4.5f * Px, face.Y)), IconPiece(leaf.Number), Color.White, 0f, new Vector2(4.5f), Px * (1f + 0.15f * swell), SpriteEffects.None, 1f);
        DuoInk.Letters(b, words, (int)(left + 14f * Px), (int)(face.Y - DuoInk.LettersHeight(words, size) / 2f), size, Carved, CarvedEdge);
    }

    private void DrawArrows(SpriteBatch b, Leaf leaf)
    {
        if (leaf.Number == _page && _pageBefore == Nothing)
        {
            float sway = 0.6f * Px * MathF.Sin((float)Age * 0.0045f);
            if (_page > Home)
                DrawPiece(b, Bits, BeforePiece, BoxOf(Before).Center.ToVector2() - new Vector2(sway * SwellOf(Before), 0f), Px * (1f + 0.12f * SwellOf(Before)));
            if (_page < Pages - 1)
                DrawPiece(b, Bits, AfterPiece, BoxOf(After).Center.ToVector2() + new Vector2(sway * SwellOf(After), 0f), Px * (1f + 0.12f * SwellOf(After)));
        }
    }

    // ------------------------------------------------------------------ words
    private readonly Dictionary<(string, int), float> _headings = new();

    private void Write(SpriteBatch b, string text, float x, float y, int widest, Color ink) => Words(text, widest).Draw(b, Spot(x, y), ink);

    /// <summary>The name of the page in large letters, as large as they fit.</summary>
    private void DrawHeading(SpriteBatch b, string text, float x, float y, int widest)
    {
        float size = SizeOf(text, 1.15f, widest, 16);
        Vector2 middle = Spot(x, y);
        int wide = DuoInk.Letters(null, text, 0, 0, size, Heading, HeadingEdge), high = DuoInk.LettersHeight(text, size);
        DuoInk.Letters(b, text, (int)(middle.X - wide / 2f), (int)(middle.Y - high / 2f), size, Heading, HeadingEdge);
    }

    /// <summary>The largest letters that fit there, measured once for each text and window.</summary>
    private float SizeOf(string text, float wanted, int widest, int tallest)
    {
        if (_headings.TryGetValue((text, Px), out float size))
            return size;
        return _headings[(text, Px)] = DuoInk.Fitting(text, wanted * Px / 4f, widest * Px, tallest * Px);
    }

    /// <summary>What a thing is and what can be done with it, for the paper at the bottom.</summary>
    private (string First, string Second) Read(int id)
    {
        Leaf leaf = Of(_page);
        switch (id)
        {
            case Close:
                return (I18n.Get("tradebook.close"), string.Empty);
            case >= Tab and < Tab + Pages:
                return (NameOf(id - Tab), I18n.Get("tradebook.turn"));
            case Before:
                return (NameOf(_page - 1), I18n.Get("tradebook.turn"));
            case After:
                return (NameOf(_page + 1), I18n.Get("tradebook.turn"));
            case > Row and < Row + Pages:
                int made = CraftsModule.MadeByKey(Game1.player, Trades[id - Row]), left = CraftsModule.LeftToNext(made);
                return (I18n.Get("crafts.book.line", new { trade = NameOf(id - Row), level = CraftsModule.LevelFor(made), made }), left > 0 ? I18n.Get("crafts.book.next", new { left }) : I18n.Get("crafts.book.master"));
            case Photo:
                if (leaf.Number == Kitchen)
                    return (NameOfRecipe(leaf.Open), I18n.Get("tradebook.kitchen.go"));
                return leaf.LastDesign != null ? (I18n.Get("tradebook.last"), I18n.Get("table.book.lay")) : (I18n.Get("tradebook.last.none"), string.Empty);
            case Measure:
                return (I18n.Get("tradebook.made", new { count = leaf.Made }), NextOf(leaf));
            case Table:
                if (leaf.Trade is not { } trade)
                    return (I18n.Get("crafts.cook.title"), I18n.Get("crafts.cook.flour", new { count = Game1.player.Items.CountId(CraftCooking.FlourId) }));
                return (I18n.Get("table.name." + trade.Key), I18n.Get("tradebook.material", new { item = ItemRegistry.GetDataOrErrorItem(trade.MaterialId).DisplayName, count = Game1.player.Items.CountId(trade.MaterialId) }));
            case >= Cut and < Cut + 24:
                int number = id - Cut;
                if (leaf.Number == Kitchen)
                    return (NameOfRecipe(number + 1), number < leaf.Open ? I18n.Get("tradebook.kitchen.go") : I18n.Get("crafts.cook.locked", new { level = CraftCooking.LevelOfType(number + 1) }));
                return (I18n.Get("crafts.mold", new { number = number + 1, total = leaf.CutCount }), number < leaf.Open ? I18n.Get("tradebook.cut.tip") : I18n.Get("table.mold.closed", new { level = LevelOf(leaf, number) }));
            case >= Work and < Work + MostWorks when id - Work < leaf.Works.Count:
                CraftDesign design = leaf.Works[id - Work].Design;
                string name = I18n.Get($"crafts.{Trades[_page]}.name", new { maker = Game1.player.Name });
                return (name, I18n.Get("table.book.lay"));
        }
        return (string.Empty, string.Empty);
    }

    private static string NameOf(int page) => I18n.Get(page == Home ? "crafts.book.title" : $"crafts.{Trades[page]}.trade");

    private static string NameOfRecipe(int type) => I18n.Get($"crafts.cook.form.{type}", new { filling = "..." });

    private static int LevelOf(Leaf leaf, int cut)
    {
        int level = 1;
        while (level < CraftsModule.MaxLevel && leaf.Trade != null && CraftsModule.MoldsAt(level, leaf.Trade) <= cut)
            level++;
        return level;
    }

    /// <summary>What the next level will open.</summary>
    private static string NextOf(Leaf leaf)
    {
        if (leaf.Level >= CraftsModule.MaxLevel)
            return I18n.Get("tradebook.next.end");
        int level = leaf.Level + 1, more = (leaf.Trade is { } trade ? CraftsModule.MoldsAt(level, trade) : CraftCooking.TypesAt(level)) - leaf.Open;
        return more <= 0 ? I18n.Get("crafts.book.next", new { left = CraftsModule.LeftToNext(leaf.Made) }) : I18n.Get(leaf.Number == Kitchen ? "tradebook.next.recipes" : "tradebook.next.cuts", new { level, count = more });
    }
}
