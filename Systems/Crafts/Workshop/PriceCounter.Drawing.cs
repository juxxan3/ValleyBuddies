using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// How the counter is seen: the street through the door and the shop windows, whoever is waiting, and in front of everybody
/// the counter, with the velvet, the scale that leans, the pile of gold and the till whose figures roll.
/// </summary>
internal sealed partial class PriceCounter
{
    private const float PanReach = 41f;
    private const double CarryMs = 380, OpenMs = 170, DrawerMs = 1500, TagMs = 480, FallMs = 760;

    private static readonly Rectangle LeftWindow = new(16, 16, 100, 46), RightWindow = new(204, 16, 100, 46), DoorHole = new(130, 24, 60, 42);
    private static readonly Rectangle BeforePiece = new(84, 104, 9, 10), AfterPiece = new(96, 104, 9, 10), ClosePiece = new(337, 494, 12, 12);
    private static readonly Color LampLight = new(255, 196, 118), NightVeil = new(12, 10, 44), ChalkInk = new(238, 242, 232), Rope = new(214, 178, 128);

    /// <summary>Where each pile of coins stands on its pan, the ones behind first, and which one gets each new coin.</summary>
    private static readonly Point[] Piles = { new(-10, -2), new(0, -2), new(10, -2), new(-15, 1), new(-5, 1), new(5, 1), new(15, 1) };
    private static readonly int[] Turns = { 4, 5, 1, 3, 6, 0, 2 };

    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawValley(b, LeftWindow, 16f, 16f, 66f, age);
        DrawValley(b, RightWindow, 120f, 120f, 66f, age);
        DrawValley(b, DoorHole, 36f, 36f, 66f, age, isMirrored: true);
        Put(b, CounterArt.Paint, CounterArt.Shop, -80f, -40f);
        DrawDoor(b);
        DrawSlate(b);
        DrawFolk(b, age);
        Put(b, CounterArt.Paint, CounterArt.Top, -80f, 104f);
        DrawLight(b, age);
        DrawTray(b, age);
        DrawBell(b);
        DrawScale(b);
        DrawPurse(b);
        DrawTill(b);
        DrawTag(b);
        DrawAir(b);
        DrawSparks(b);

        DrawTitle(b);
        DrawStrip(b);
        DrawNote(b);
        DrawPiece(b, Game1.mouseCursors, ClosePiece, MiddleOf(Close), Px * (0.95f + 0.16f * SwellOf(Close)));
        DrawHand(b);
        DrawDark(b);
        drawMouse(b, false, _grabbed != Nothing || Over is not (Nothing or Close or Slate) ? DevicePieces.GrabCursor : -1);
    }

    // ------------------------------------------------------------------ the shop
    /// <summary>The door opens to the street, so from here it gets narrower towards its hinges, with its sign on it.</summary>
    private void DrawDoor(SpriteBatch b)
    {
        float open = Ease(_door), wide = 1f - 0.84f * open;
        Color shade = Color.Lerp(Color.White, new Color(150, 128, 156), open);
        b.Draw(CounterArt.Bits, Whole(Spot(130f, 24f)), CounterArt.Leaf, shade, 0f, Vector2.Zero, new Vector2(wide * Px, Px), SpriteEffects.None, 1f);

        // turned around, the sun of the sign gives way to the moon
        float spin = Age - _signAt is var since and >= 0 ? (float)Math.Clamp(since / SignMs, 0, 1) : 0f, face = MathF.Cos(spin * MathF.PI), swing = MathF.Sin((float)Age * 0.0016f) * 0.03f + _bellSwing * 0.35f + SwellOf(Sign) * MathF.Sin((float)Age * 0.008f) * 0.08f;
        Vector2 nail = Spot(130f + 29.5f * wide, 32.5f);
        b.Draw(CounterArt.Bits, nail, CounterArt.Open, face >= 0f ? shade : Under(shade, new Color(118, 104, 150)), swing, new Vector2(9.5f, 0.5f), new Vector2(Math.Max(0.1f, MathF.Abs(face)) * wide * Px, Px), SpriteEffects.None, 1f);
        if (face < -0.2f)
            CloudBits.Draw(b, CloudBit.Moon, nail + new Vector2(0f, 13f * Px), Color.White, Px * -face * 0.9f);
        b.Draw(CounterArt.Bits, Spot(198.5f, 22.5f), CounterArt.DoorBell, Color.White, _bellSwing, new Vector2(6.5f, 0.5f), Px, SpriteEffects.None, 1f);
    }

    /// <summary>At night the lamps give light, and so does the one over the counter, that hangs too high to be seen.</summary>
    private void DrawLight(SpriteBatch b, float age)
    {
        // a shop that is open is well lit: the dark stays outside
        float night = Valley.Night;
        if (night > 0.01f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), NightVeil * (0.27f * night));
        float lamps = 0.05f + 0.13f * night, beat = 1f + 0.05f * MathF.Sin(age * 0.004f) * MathF.Sin(age * 0.0023f + 1f);
        for (int i = 0; i < 2; i++)
        {
            Vector2 lamp = Spot(i == 0 ? 121f : 199f, 42f);
            DuoInk.Soft(b, lamp, 170f * Px, 150f * Px, LampLight, lamps * beat);
            DuoInk.Soft(b, lamp, 26f * Px, 30f * Px, LampLight, (0.12f + 0.4f * night) * beat);
        }
        DuoInk.Soft(b, Spot(160f, 132f), 380f * Px, 130f * Px, LampLight, lamps * 0.8f);
    }

    // ------------------------------------------------------------------ the slate
    private (Good? Of, int Ask, int Px) _slateOf;
    private CloudText? _odds, _average;
    private int _brings;
    private bool _isBest;

    /// <summary>In chalk: how often it would be sold at that price, one stroke for each paddle, and what it brings on average.</summary>
    private void DrawSlate(SpriteBatch b)
    {
        // in a taller window the ceiling is farther away
        Fill(b, 138f, -40f, 2f, 35f, Rope);
        Fill(b, 181f, -40f, 2f, 35f, Rope);
        Put(b, CounterArt.Bits, CounterArt.Slate, 127f + ShakeOf(Slate) / Px, -6f);
        if (SwellOf(Slate) is var swell and > 0.01f)
            Fill(b, 131f, 3f, 58f, 18f, DuoInk.Glow(ChalkInk, 0.07f * swell));
        if (Shown is not { } good)
        {
            CloudBits.Draw(b, CloudBit.Heart, Spot(160f, 12f), ChalkInk * 0.7f, Px);
            return;
        }
        double odds = good.OddsAt(good.Ask);
        if (_slateOf != (good, good.Ask, Px))
        {
            _slateOf = (good, good.Ask, Px);
            _brings = (int)Math.Round(odds * good.Ask / 100) * 100;
            _isBest = good.Ask == good.Best;
            _odds = CloudText.InRoom($"{(int)Math.Round(odds * 100)}%", 20 * Px, Px);
            _average = CloudText.InRoom(PriceText(_brings), 34 * Px, Px);
        }

        // the cloth goes by, and what is written after it comes out little by little
        float since = (float)(Age - _changedAt), seen = Math.Clamp(since / 300f, 0.12f, 1f);
        if (since < 260f)
            Fill(b, 131f + since / 260f * 46f, 3f, 12f, 18f, ChalkInk * 0.16f);
        Color ink = ChalkInk * (0.94f * seen);
        _odds!.Draw(b, Spot(134f, 7.5f) + new Vector2(_odds.Width / 2f, 0f), ink);
        for (int i = 0; i < 10; i++)
        {
            double wish = odds * 10 - i;
            Fill(b, 154f + i * 3f + (i > 4 ? 2f : 0f), 5f + Hash(i, 3) % 2, 1f, 6f, ChalkInk * (seen * (wish >= 0.75 ? 0.95f : wish >= 0.25 ? 0.5f : 0.16f)));
        }
        Put(b, CounterArt.Bits, CounterArt.ChalkCoins, 133f, 12f, Color.White * seen);
        _average!.Draw(b, Spot(147f, 16.5f) + new Vector2(_average.Width / 2f, 0f), ink);
        if (_isBest)
            CloudBits.Draw(b, CloudBit.Star, Spot(183f, 16.5f), Color.White * seen, Px * (1f + 0.12f * MathF.Sin((float)Age * 0.005f)), MathF.Sin((float)Age * 0.002f) * 0.16f);
    }

    // ------------------------------------------------------------------ the velvet
    private bool IsOut(Good good) => good == Shown && Age >= _comesSince || good == _leaves && Age - _leavesSince < CarryMs || _isCarried && _grabbed is >= Cell and < Cell + Cells && InCell(_grabbed) == good;

    private void DrawTray(SpriteBatch b, float age)
    {
        for (int i = 0; i < Cells; i++)
        {
            int id = Cell + i;
            if (InCell(id) is not { } good)
                break;
            Point corner = CellAt(id);
            float swell = SwellOf(id), light = 0.13f * swell + (_next == _page * Cells + i ? 0.13f + 0.1f * MathF.Sin(age * 0.012f) : 0f);
            if (light > 0.01f)
                Fill(b, corner.X, corner.Y, 17f, 17f, DuoInk.Glow(new Color(255, 214, 160), light));
            Vector2 middle = Spot(corner.X + 8.5f, corner.Y + 8.5f);
            if (IsOut(good))
                DrawItem(b, good.Item, middle, Px, 0.26f);
            else
                DrawItemUp(b, good.Item, middle - new Vector2(0f, swell * Px), Px * (1f + 0.08f * swell), swell * Px);
            if (good.IsTied)
                Put(b, CounterArt.Bits, CounterArt.SmallTag, corner.X + 6f, corner.Y + 9f);
        }
        if (Pages < 2)
            return;
        Texture2D bits = WardrobeModule.Art(WorkTable.BitsAsset);
        DrawPiece(b, bits, BeforePiece, MiddleOf(Before) - new Vector2(SwellOf(Before) * Px, 0f), Px * (1f + 0.1f * SwellOf(Before)));
        DrawPiece(b, bits, AfterPiece, MiddleOf(After) + new Vector2(SwellOf(After) * Px, 0f), Px * (1f + 0.1f * SwellOf(After)));
        for (int i = 0; i < Pages; i++)
            Fill(b, 31f - Pages * 2f + i * 4f, 159f, 2f, 2f, i == _page ? new Color(255, 226, 130) : new Color(96, 44, 34));
    }

    private void DrawBell(SpriteBatch b)
    {
        bool isDown = Age - _bellAt is >= 0 and < 130;
        Put(b, CounterArt.Bits, isDown ? CounterArt.BellDown : CounterArt.Bell, BellAt.X, BellAt.Y - (isDown ? 0f : MathF.Round(SwellOf(Bell))));
    }

    // ------------------------------------------------------------------ the scale
    /// <summary>Where the foot of a pan is, in squares: -1 the one of the piece, 1 the one of the gold.</summary>
    private Vector2 PanSpot(int side) => new(ScaleAt.X + side * PanReach * MathF.Cos(_tilt), ScaleAt.Y + side * PanReach * MathF.Sin(_tilt));

    private Vector2 PanAt(int side)
    {
        Vector2 foot = PanSpot(side);
        return Spot(foot.X, foot.Y - 12f);
    }

    /// <summary>The middle of each coin of the pile.</summary>
    private Vector2 CoinAt(int i)
    {
        Vector2 foot = PanSpot(1);
        Point pile = Piles[Turns[i % Piles.Length]];
        return Spot(foot.X + pile.X + 0.5f, foot.Y + pile.Y - 13.5f - i / Piles.Length * 2);
    }

    private void DrawScale(SpriteBatch b)
    {
        Texture2D bits = CounterArt.Bits;
        Vector2 pivot = Spot(ScaleAt.X + 0.5f, ScaleAt.Y + 0.5f);
        b.Draw(bits, pivot, CounterArt.Arm, Color.White, _tilt, new Vector2(44.5f, 3.5f), Px, SpriteEffects.None, 1f);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2 foot = PanSpot(side);
            Put(b, bits, CounterArt.Pan, foot.X - 24.5f, foot.Y - 19f);
        }
        Put(b, bits, CounterArt.Base, 104f, 126f);
        b.Draw(bits, pivot, CounterArt.Needle, Color.White, _tilt * 4f, new Vector2(3.5f, 17.5f), Px, SpriteEffects.None, 1f);

        if (_leaves is { } old && Age - _leavesSince is var gone and >= 0 and < CarryMs)
            DrawGood(b, old, 1f - (float)(gone / CarryMs), 0f);
        if (Shown is { } good && Age >= _comesSince)
            DrawGood(b, good, (float)Math.Clamp((Age - _comesSince) / CarryMs, 0, 1), Math.Max(SwellOf(Show), (float)Math.Clamp(1 - (Age - _crankAt - 900) / 500, 0, 1) * (Age > _crankAt + 600 ? 0.8f : 0f)));

        float over = SwellOf(Coins);
        if (over > 0.01f && _coins > 0)
            DuoInk.Soft(b, PanAt(1) - new Vector2(0f, 4f * Px), 64f * Px, 34f * Px, new Color(255, 214, 120), 0.3f * over);
        float shake = ShakeOf(Coins);
        for (int pile = 0; pile < Piles.Length; pile++)
        {
            for (int i = Array.IndexOf(Turns, pile); i < _coins; i += Piles.Length)
                b.Draw(bits, Whole(CoinAt(i) + new Vector2(shake, 0f)), CounterArt.Coin, Color.White, 0f, new Vector2(6f, 3.5f), Px, SpriteEffects.None, 1f);
        }
    }

    /// <summary>A piece on its way from its velvet to the scale, or the other way around.</summary>
    /// <param name="t">0 in the tray, 1 on the scale.</param>
    private void DrawGood(SpriteBatch b, Good good, float t, float glow)
    {
        ShowPiece look = good.Look;
        // as large as it fits, with every dot of the same size
        float size = Math.Max(1f, MathF.Floor(Math.Min(2f * Px, Math.Min(44f * Px / Math.Max(1, look.Filled.Width), 34f * Px / Math.Max(1, look.Filled.Height))))), small = 15f * Px / Math.Max(look.Wide, look.Tall);
        Vector2 foot = PanSpot(-1), floor = Spot(foot.X, foot.Y - 10.5f);
        var seat = new Vector2(floor.X - (look.Filled.Center.X - look.Wide / 2f) * size, floor.Y - (look.Filled.Bottom - look.Tall / 2f) * size);
        if (t >= 1f)
        {
            DrawShade(b, floor + new Vector2(0f, 1.5f * Px));
            look.Draw(b, Whole(seat), size, Color.White, 0f, glow);
            return;
        }
        int at = _goods.IndexOf(good);
        Point cell = CellAt(Cell + at % Cells);
        Vector2 home = at / Cells == _page ? Spot(cell.X + 8.5f, cell.Y + 8.5f) : Spot(30f, 170f);
        float way = Ease(t);
        look.Draw(b, Vector2.Lerp(home, seat, way) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 26f * Px), MathHelper.Lerp(small, size, way), Color.White, MathF.Sin(t * MathF.PI) * 0.35f);
    }

    // ------------------------------------------------------------------ the gold
    private void DrawPurse(SpriteBatch b)
    {
        // it swells with every coin that goes in, and shrinks with every one that goes out
        float beat = 0f;
        foreach ((_, _, double since, bool isIn) in _air)
            beat += isIn ? -0.04f * (1f - (float)Math.Clamp((Age - since) / 160, 0, 1)) : 0.04f * (float)Math.Clamp((Age - since - CoinMs + 100) / 100, 0, 1);
        beat = Math.Clamp(beat, -0.07f, 0.07f) + 0.05f * SwellOf(Purse);
        b.Draw(CounterArt.Bits, Whole(Spot(PurseAt.X + 16f, PurseAt.Y + 30f) + new Vector2(ShakeOf(Purse), 0f)), CounterArt.Purse, Color.White, 0f, new Vector2(16f, 30f), new Vector2(1f - beat * 0.5f, 1f + beat) * Px, SpriteEffects.None, 1f);
    }

    /// <summary>Coins on their way, that turn in the air.</summary>
    private void DrawAir(SpriteBatch b)
    {
        foreach ((Vector2 from, Vector2 to, double since, _) in _air)
        {
            float t = (float)Math.Clamp((Age - since) / CoinMs, 0, 1);
            DrawCoin(b, Vector2.Lerp(from, to, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 22f * Px), t * MathF.Tau * 1.5f);
        }
    }

    private void DrawCoin(SpriteBatch b, Vector2 at, float turn) =>
        b.Draw(CounterArt.Bits, Whole(at), CounterArt.CoinFace, Color.White, 0f, new Vector2(5.5f), new Vector2(Math.Max(0.16f, MathF.Abs(MathF.Cos(turn))) * Px, Px), SpriteEffects.None, 1f);

    // ------------------------------------------------------------------ the till
    private void DrawTill(SpriteBatch b)
    {
        Texture2D bits = CounterArt.Bits;
        float pull = (float)(Age - _crankAt), jolt = pull < 300f ? MathF.Round(MathF.Sin(pull * 0.05f) * 1.4f * (1f - pull / 300f)) : 0f, top = TillAt.Y + jolt;
        Put(b, bits, CounterArt.Till, TillAt.X, top);

        // its gold is painted behind the drawer
        float open = Ease(Math.Clamp((pull - 240f) / (float)OpenMs, 0f, 1f) * (1f - Math.Clamp((pull - (float)DrawerMs) / 240f, 0f, 1f)));
        Put(b, bits, CounterArt.Drawer, TillAt.X + 4f, top + 55f + MathF.Round(open * 9f));
        DrawCrank(b, Spot(TillAt.X + 78.5f, top + 41.5f), pull);

        for (int i = 0; i < Reels; i++)
        {
            int row = Math.Clamp((int)MathF.Round(_reels[i] * CounterArt.Glass.Height), 0, CounterArt.Reel.Height - CounterArt.Glass.Height);
            Put(b, bits, new Rectangle(CounterArt.Reel.X, CounterArt.Reel.Y + row, CounterArt.Reel.Width, CounterArt.Glass.Height), TillAt.X + 11f + i * 9f, top + 13f);
        }
        Put(b, bits, CounterArt.Glass, TillAt.X + 10f, top + 13f);
        for (int i = 0; i < CounterArt.Keys.Length; i++)
        {
            bool isDown = _pressed == Key + i && (Age - _pressedAt < 120 || _grabbed == Key + i);
            Put(b, bits, CounterArt.Keys[i], TillAt.X + 11f + i * 11f + ShakeOf(Key + i) / Px, top + 33f + (isDown ? 3f : -MathF.Round(SwellOf(Key + i))));
        }
    }

    /// <summary>It is pulled towards us: seen from the front it gets shorter, then it points down, and it goes back up on its spring.</summary>
    private void DrawCrank(SpriteBatch b, Vector2 pivot, float pull)
    {
        const float lean = 0.35f, far = 2.7f;
        float way = 0.16f * SwellOf(Crank);
        if (pull is >= 0f and < 240f)
            way = far * Ease(pull / 240f);
        else if (pull >= 240f && pull < PullMs)
            way = (pull - 240f) / ((float)PullMs - 240f) is var back ? far * MathF.Pow(1f - back, 2f) * MathF.Abs(MathF.Cos(back * 7f)) : 0f;
        float tall = MathF.Cos(way), near = 1f + 0.22f * MathF.Abs(MathF.Sin(way));
        bool isDown = tall < 0f;
        // what points down is drawn upside down: a negative size would not be drawn at all
        b.Draw(CounterArt.Bits, pivot, CounterArt.Crank, Color.White, (isDown ? -lean : lean) + ShakeOf(Crank) * 0.03f, new Vector2(4.5f, isDown ? 4.5f : 28.5f), new Vector2(near, Math.Max(0.14f, MathF.Abs(tall))) * Px, isDown ? SpriteEffects.FlipVertically : SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ the tag
    /// <summary>The tag flies out of the till, is tied to its piece and hangs over the edge of the counter; if the price is changed it falls.</summary>
    private void DrawTag(SpriteBatch b)
    {
        Vector2 hang = Spot(65.5f, 155.5f);
        if (Age - _fallsAt is var fell and >= 0 and < FallMs)
        {
            float t = (float)(fell / FallMs);
            DrawPaperTag(b, hang + new Vector2(t * 5f, t * t * 40f - MathF.Sin(t * MathF.PI) * 6f) * Px, t * 1.2f, _fallen, PaperSign.Pale, 1f - t * t);
        }
        if (Shown is not { IsTied: true } good || Age - _comesSince < CarryMs)
            return;
        float way = Ease((float)Math.Clamp((Age - _crankAt - 260) / TagMs, 0, 1)), tied = (float)Math.Min(Age - _crankAt - 260 - TagMs, Age - _comesSince - CarryMs);
        if (way <= 0f)
            return;
        Vector2 from = Spot(TillAt.X + 40f, TillAt.Y + 60f), at = Vector2.Lerp(from, hang, way) - new Vector2(0f, MathF.Sin(way * MathF.PI) * 46f * Px);
        float swing = way < 1f ? way * MathF.Tau : MathF.Sin(tied * 0.011f) * 0.2f * MathF.Max(0f, 1f - tied / 1500f) + MathF.Sin((float)Now * 0.0016f) * 0.02f - _tilt * 0.4f;
        if (way >= 1f)
        {
            // the thread that ties it to the piece
            Vector2 knot = PanAt(-1) + new Vector2(-12f * Px, -1f * Px);
            int dots = (int)(Vector2.Distance(knot, at) / Math.Max(1f, Px * 0.5f)) + 1, thick = Math.Max(2, Px * 3 / 4);
            for (int i = 0; i <= dots; i++)
            {
                float t = i / (float)dots;
                Vector2 dot = Vector2.Lerp(knot, at, t) + new Vector2(MathF.Sin(t * MathF.PI) * -5f, MathF.Sin(t * MathF.PI) * 3f) * Px;
                b.Draw(Game1.staminaRect, new Rectangle((int)dot.X, (int)dot.Y, thick, thick), (i / 3 & 1) == 0 ? new Color(250, 232, 190) : new Color(206, 164, 108));
            }
        }
        int mood = CraftTags.Mood(good.Ask, good.Usual, good.Quality);
        DrawPaperTag(b, at, swing, _tagText, mood == 0 ? new Color(40, 120, 60) : mood == 1 ? PaperSign.Ink : new Color(176, 52, 36), 1f);
    }

    /// <summary>A tag by its eyelet, with its figures, that turn with the paper.</summary>
    private void DrawPaperTag(SpriteBatch b, Vector2 at, float turn, string text, Color ink, float strength)
    {
        var eyelet = new Vector2(5.5f, 8.5f);
        b.Draw(CounterArt.Bits, at + new Vector2(Px, 2f * Px), CounterArt.Tag, Color.Black * (0.32f * strength), turn, eyelet, Px, SpriteEffects.None, 1f);
        b.Draw(CounterArt.Bits, at, CounterArt.Tag, Color.White * strength, turn, eyelet, Px, SpriteEffects.None, 1f);
        if (text.Length == 0)
            return;
        (SpriteFont font, float larger) = CloudText.LettersOf(Px);
        Vector2 letters = font.MeasureString(text);
        var middle = new Vector2(19.5f * Px * MathF.Cos(turn), 19.5f * Px * MathF.Sin(turn));
        b.DrawString(font, text, at + middle, ink * strength, turn, letters / 2f, Math.Min(larger, 28f * Px / letters.X), SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ the hand
    private void DrawHand(SpriteBatch b)
    {
        if (!_isCarried || _grabbed == Nothing)
            return;
        var hand = new Vector2(Mouse.X, Mouse.Y);
        if (_grabbed is Purse or Coins)
            DrawCoin(b, hand, (float)(Age - _grabbedSince) * 0.004f);
        else if (InCell(_grabbed) is { } good)
            DrawItemUp(b, good.Item, hand, Px * 1.1f, 3f * Px);
    }
}
