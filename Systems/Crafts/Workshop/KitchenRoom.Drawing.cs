using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// How the kitchen is drawn, from the farthest to the nearest: the valley of this very hour through its two windows, the room,
/// whoever is behind the counter, the dining room, the light, what is chosen at the pantry, and the work of the hands.
/// </summary>
internal sealed partial class KitchenRoom
{
    /// <summary>The holes of the painting where its windows are.</summary>
    private static readonly Rectangle SmallWindow = new(394, 14, 92, 58), LargeWindow = new(958, 12, 160, 80);

    private static readonly Rectangle PlaquePiece = new(110, 52, 94, 20), LockPiece = new(226, 52, 12, 14), BeforePiece = new(84, 104, 9, 10), AfterPiece = new(96, 104, 9, 10), ClosePiece = new(337, 494, 12, 12);

    private static readonly Color Gold = new(255, 214, 96), LampLight = new(255, 196, 118), FireLight = new(255, 138, 56), NightVeil = new(12, 10, 44), ChalkInk = new(238, 242, 232), Unknown = new(58, 30, 34),
        Carved = new(255, 244, 214), CarvedEdge = new(86, 34, 22);

    /// <summary>What each dish of the shelves is filled with while nothing has been chosen.</summary>
    private static readonly Color[] Samples =
    {
        new(200, 60, 70), new(240, 140, 50), new(196, 110, 70), new(220, 170, 90), new(226, 70, 90), new(170, 90, 50), new(120, 190, 80), new(214, 64, 48),
        new(150, 84, 52), new(246, 170, 190), new(120, 72, 48), new(255, 160, 40), new(250, 180, 210), new(250, 130, 100), new(220, 80, 60), new(240, 200, 90),
        new(90, 90, 190), new(250, 210, 80), new(180, 220, 140), new(170, 100, 60), new(230, 160, 40), new(240, 180, 70), new(190, 40, 80), new(240, 110, 170),
    };

    private static Texture2D Tools => WardrobeModule.Art(WorkTable.BitsAsset);

    // ------------------------------------------------------------------ small tools
    /// <summary>Whether any of this part of the room is inside of the window.</summary>
    private bool IsSeen(float x, float wide) => Left + (x + wide) * Px > 0f && Left + x * Px < width;

    /// <summary>A tool of the kitchen by its middle, with its shadow, that rises when it is pointed at.</summary>
    private void PutThing(SpriteBatch b, Rectangle piece, float x, float y, float swell, float aside = 0f)
    {
        Vector2 middle = Spot(x, y) + new Vector2(aside, 0f);
        DrawPiece(b, KitchenArt.Bits, piece, Whole(middle - new Vector2(0f, MathF.Round(swell) * Px)), Px, swell * Px);
    }

    // ------------------------------------------------------------------ everything
    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawWindow(b, SmallWindow, age);
        DrawWindow(b, LargeWindow, age);
        b.Draw(KitchenArt.Room, Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawHearth(b, age);
        DrawGuests(b, isAtTable: false);
        DrawDining(b, age);
        DrawLight(b, age);
        DrawPantry(b, age);
        DrawWorks(b);
        DrawServed(b, age);
        DrawSparks(b);

        DrawPlaque(b);
        DrawResult(b);
        DrawStrip(b);
        DrawNote(b);
        Rectangle close = BoxOf(Close);
        if (_act is Act.Choosing or Act.Boarding or Act.Cutting or Act.Cooking or Act.Returning)
            DrawPiece(b, Game1.mouseCursors, ClosePiece, new Vector2(close.Center.X, close.Center.Y), Px * (0.95f + 0.16f * SwellOf(Close)));
        DrawHand(b);
        DrawDark(b);

        bool isWorking = Worker != null && Over is Hands or Nothing;
        if (isWorking && Worker is { HidesHand: true })
            return;
        bool canGrab = isWorking ? Worker is { CanGrab: true } : Over is not (Nothing or Close or Hands);
        drawMouse(b, false, canGrab || _grabbed != Nothing ? DevicePieces.GrabCursor : -1);
    }

    // ------------------------------------------------------------------ the valley through the windows
    /// <summary>What is far away moves less than the room when you walk along it.</summary>
    private void DrawWindow(SpriteBatch b, Rectangle hole, float age)
    {
        if (!IsSeen(hole.X, hole.Width))
            return;
        float middle = hole.Center.X, room = (ViewWide - hole.Width) / 2f - 1f, far = Math.Clamp((_eye + Wide / 2f - middle) * 0.07f, -room, room), left = middle - ViewWide / 2f;
        DrawValley(b, hole, left + far * 0.5f, left + far, hole.Bottom + 4f, age);
    }

    // ------------------------------------------------------------------ the hearth
    private void DrawHearth(SpriteBatch b, float age)
    {
        if (!IsSeen(556f, 320f))
            return;
        // whoever is there takes the place of the pot of spoons
        if (_guests.Count < 2)
            Put(b, KitchenArt.Bits, KitchenArt.Spoons, _guests.Count == 0 ? 566f : 831f, 69f);
        if (_work is OvenWork)
            return;
        for (int i = 0; i < 3; i++)
        {
            Rectangle flame = WorkArt.Flames[(int)(age / 115f + i * 1.7f) % WorkArt.Flames.Length];
            Put(b, WorkArt.Sheet, flame, 690f + i * 22f, 146f, null, i == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
        }
    }

    // ------------------------------------------------------------------ light
    /// <summary>At night the room is dark, and what gives light, gives it.</summary>
    private void DrawLight(SpriteBatch b, float age)
    {
        float night = Valley.Night;
        if (night > 0.01f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), NightVeil * (0.46f * night));
        float lamps = 0.05f + 0.34f * night, beat = 1f + 0.05f * MathF.Sin(age * 0.004f) * MathF.Sin(age * 0.0023f + 1f);
        Glow(160f, 74f, 340f, 190f, LampLight, lamps);
        Glow(440f, 78f, 260f, 170f, LampLight, lamps);
        Glow(1155f, 50f, 150f, 130f, LampLight, lamps * beat);
        Glow(1155f, 50f, 34f, 30f, LampLight, (0.12f + 0.4f * night) * beat);
        Glow(1038f, 120f, 330f, 150f, LampLight, 0.24f * night * beat);
        if (AreCandlesLit)
        {
            for (int side = -1; side <= 1; side += 2)
                Glow(TableX + side * CandleAside, CandleTop + 2f, 56f, 52f, LampLight, 0.5f * (0.9f + 0.1f * MathF.Sin(age * 0.011f + side)));
        }
        float fire = 0.8f + 0.2f * MathF.Sin(age * 0.008f) * MathF.Sin(age * 0.0037f + 1f);
        Glow(720f, 138f, 150f, 110f, FireLight, (0.10f + 0.34f * night) * fire);
        Glow(720f, 97f, 190f, 90f, FireLight, (0.05f + 0.22f * night) * fire);
        if (night > 0.9f && !Valley.IsRaining)
            Glow(1038f, 60f, 230f, 120f, new Color(110, 140, 230), 0.16f);

        void Glow(float x, float y, float wide, float tall, Color light, float strength)
        {
            if (IsSeen(x - wide / 2f, wide))
                DuoInk.Soft(b, Spot(x, y), wide * Px, tall * Px, light, strength);
        }
    }

    /// <summary>The sun comes in through the large window and lies down on the rug, with dust floating in it.</summary>
    private void DrawSunbeam(SpriteBatch b, float age)
    {
        float day = (1f - Valley.Night) * (Valley.IsRaining || Valley.IsSnowing ? 0.3f : 1f);
        if (day < 0.06f)
            return;
        Color sun = Valley.Sky switch { 0 => new Color(255, 206, 180), 2 => new Color(255, 178, 110), _ => new Color(255, 244, 206) };
        for (int i = 0; i < 41; i++)
        {
            float t = i / 40f, y = 98f + i * 2f;
            Fill(b, 962f + t * 22f, y, 152f + t * 26f, 2f, DuoInk.Glow(sun, day * (0.11f - 0.055f * t)));
        }
        for (int i = 0; i < 18; i++)
        {
            float t = (age / 9000f + SkyCanvas.Dice(i, 1, 9)) % 1f, y = 172f - t * 100f, x = 966f + SkyCanvas.Dice(i, 2, 9) * 146f + (y - 98f) * 0.27f + MathF.Sin(age * 0.0008f + i) * 5f;
            Fill(b, x, y, 0.5f, 0.5f, DuoInk.Glow(sun, day * 0.8f * MathF.Sin(t * MathF.PI)));
        }
    }

    // ------------------------------------------------------------------ the pantry
    private void DrawPantry(SpriteBatch b, float age)
    {
        if (!IsSeen(0f, 324f))
            return;
        // at night everything here is under a warm lamp
        Color light = Color.Lerp(Color.White, new Color(232, 214, 226), Valley.Night);
        DrawPlates(b, light);
        DrawDishes(b, light);
        DrawCrate(b, light);
        DrawRings(b, age);
        DrawFlour(b, light);
        DrawBoard(b);
        DrawCookIt(b, age);
    }

    /// <summary>A wave that goes from one end of the shelves to the other when what they show has changed.</summary>
    /// <param name="place">From 0 on the left to 1 on the right.</param>
    private float WaveAt(float place)
    {
        double since = Age - _waveAt;
        if (since is < 0 or > 700)
            return 0f;
        float t = (float)since / 460f - place;
        return t is > 0f and < 0.5f ? MathF.Sin(t * MathF.Tau) : 0f;
    }

    private void DrawPlates(SpriteBatch b, Color light)
    {
        for (int i = 0; i < CraftCooking.PlateCount; i++)
        {
            float x = 11.5f + 15f * i, swell = SwellOf(Plate + i), y = 28.5f - MathF.Round(2f * swell) - MathF.Round(2f * WaveAt(i / 18f));
            Vector2 middle = Whole(Spot(x, y));
            if (i == _plate)
                b.Draw(KitchenArt.Bits, middle, KitchenArt.PlateRing, Color.White, 0f, new Vector2(9.5f), Px, SpriteEffects.None, 1f);
            b.Draw(KitchenArt.Bits, middle, KitchenArt.PlateUp, Under(light, KitchenArt.Crockery[i]), 0f, new Vector2(7.5f), Px, SpriteEffects.None, 1f);
        }
    }

    /// <summary>
    /// The twenty-four dishes on their shelves. The one that is chosen is seen as it will be, with its crockery, its color and
    /// what it has on top; of those that are not known yet there is only the shape.
    /// </summary>
    private void DrawDishes(SpriteBatch b, Color light)
    {
        Texture2D sheet = Game1.content.Load<Texture2D>(CraftCooking.TextureName);
        SObject? main = ItemOf(_picked[0]);
        int garnish = CraftCooking.GarnishOf(ItemOf(_picked[1]));
        var origin = new Vector2(8f);
        for (int i = 0; i < CraftCooking.TypeCount; i++)
        {
            int id = Dish + i, column = i % 12;
            bool isOpen = i < _open, isChosen = i == _kind - 1;
            float swell = SwellOf(id), bob = isChosen ? 0.6f + 0.6f * MathF.Sin((float)Age * 0.004f) : 0f;
            Vector2 middle = Whole(Spot(113.5f + 17f * column, i < 12 ? 20f : 42f) + new Vector2(ShakeOf(id), 0f)), up = new(0f, (MathF.Round(swell + bob) + MathF.Round(3f * WaveAt(column / 12f * 0.5f))) * Px);
            if (isChosen)
                DuoInk.Soft(b, middle, 30f * Px, 30f * Px, Gold, 0.55f + 0.12f * MathF.Sin((float)Age * 0.005f));
            int sprite = CraftCooking.SpriteOf(i + 1, isChosen ? _plate : 0, isChosen ? garnish : 0);
            Rectangle dish = CraftCooking.SourceOf(sprite), filling = CraftCooking.SourceOf(sprite + 1);
            b.Draw(sheet, middle + new Vector2(0.5f, 1f) * Px, dish, Color.Black * 0.35f, 0f, origin, Px, SpriteEffects.None, 1f);
            b.Draw(sheet, middle - up, dish, isOpen ? light : Unknown, 0f, origin, Px, SpriteEffects.None, 1f);
            b.Draw(sheet, middle - up, filling, isOpen ? Under(light, isChosen && main != null ? CraftCooking.ColorOf(main) : Samples[i]) : Unknown, 0f, origin, Px, SpriteEffects.None, 1f);
            if (!isOpen && swell > 0.05f)
                DrawPiece(b, Tools, LockPiece, middle, Px, 0f, 0f, SpriteEffects.None, Math.Min(1f, swell * 1.6f));
        }
    }

    /// <summary>What there is in the bag, in its crate. What is already on the board has left its place empty.</summary>
    private void DrawCrate(SpriteBatch b, Color light)
    {
        if (_bag.Count == 0)
        {
            CloudText none = Words(_emptyText, 74);
            int tall = (int)MathF.Ceiling(none.Height / Px) + 14;
            PaperSign.DrawCard(b, Px, Box(10, 104 - tall / 2, 88, tall));
            none.Draw(b, Spot(54f, 103.5f), PaperSign.Ink);
            return;
        }
        for (int i = 0; i < Cells && _page * Cells + i < _bag.Count; i++)
        {
            (SObject item, int count) = _bag[_page * Cells + i];
            int id = Cell + i;
            float swell = SwellOf(id), x = 9f + i % Columns * 18f, y = 67f + i / Columns * 18f;
            bool isAway = Array.IndexOf(_picked, item.ItemId) >= 0 || _grabbed == id && IsCarried;
            if (swell > 0.02f)
                Fill(b, x + 1f, y + 1f, 16f, 16f, new Color(255, 250, 226) * (0.5f * swell));
            Vector2 middle = Spot(x + 9f, y + 9f);
            if (isAway)
                DrawItem(b, item, middle, Px, 0.3f);
            else
                DrawItemUp(b, item, middle - new Vector2(0f, MathF.Round(swell * 1.4f) * Px), Px, swell * Px);
            if (count > 1)
            {
                float digits = Math.Max(2f, MathF.Floor(Px * 0.75f));
                Utility.drawTinyDigits(Math.Min(count, 999), b, Whole(Spot(x + 17.5f, y + 17.5f) - new Vector2(Utility.getWidthOfTinyDigitString(Math.Min(count, 999), digits), 7f * digits)), digits, 1f, light * (isAway ? 0.5f : 1f));
            }
            if (_loved.Contains(item.ItemId))
                CloudBits.Draw(b, CloudBit.HeartSmall, Whole(Spot(x + 3.5f, y + 4f)), Color.White, Px * (0.9f + 0.16f * MathF.Max(0f, MathF.Sin((float)Age * 0.006f + i))));
        }
        if (Pages < 2)
            return;
        foreach (int id in new[] { Before, After })
        {
            Rectangle box = BoxOf(id);
            DrawPiece(b, Tools, id == Before ? BeforePiece : AfterPiece, Whole(new Vector2(box.Center.X, box.Center.Y)), Px, SwellOf(id) * Px);
        }
    }

    /// <summary>The two rings of the cutting board: what the dish is made of, and something else if you like.</summary>
    private void DrawRings(SpriteBatch b, float age)
    {
        // they go through the air to the marble, along with the eyes
        if (_act == Act.Boarding && _eyeFrom < Stops[1])
        {
            for (int ring = 0; ring < 2; ring++)
            {
                if (ItemOf(_picked[ring]) is not { } thrown)
                    continue;
                float t = (float)Math.Clamp((Since - ring * 70) / 430, 0, 1);
                Vector2 at = Vector2.Lerp(new Vector2(ring == 0 ? 127f : 167f, 122f), new Vector2(440f, -30f), t);
                DrawItem(b, thrown, Spot(at.X, at.Y - MathF.Sin(t * MathF.PI) * 34f), MathF.Floor(Px * 1.5f));
            }
            return;
        }
        if (_act is not (Act.Choosing or Act.Returning))
            return;

        int near = IsCarried ? RingAt(Mouse) : Nothing;
        float beat = 0.5f + 0.5f * MathF.Sin(age * 0.005f), larger = MathF.Floor(Px * 1.5f);
        for (int ring = 0; ring < 2; ring++)
        {
            int id = Slot + ring;
            Vector2 middle = Whole(Spot(ring == 0 ? 127f : 167f, 122f) + new Vector2(ShakeOf(id), 0f));
            SObject? food = ItemOf(_picked[ring]);
            float glow = IsCarried && (ring == near || near == Nothing) ? (ring == near ? 0.8f : 0.3f + 0.2f * beat) : food == null && ring == 0 ? 0.16f + 0.22f * beat : 0.35f * SwellOf(id);
            if (glow > 0.02f)
                DuoInk.Soft(b, middle, 42f * Px, 42f * Px, Gold, glow);
            bool isComing = _flights.Exists(flight => flight.Lands == ring), isInHand = _grabbed == id && IsCarried;
            if (food == null || isComing)
                continue;
            if (isInHand)
                DrawItem(b, food, middle, larger, 0.25f);
            else
                DrawItemUp(b, food, middle - new Vector2(0f, MathF.Round(SwellOf(id) * 1.6f) * Px), larger, SwellOf(id) * Px);
        }
    }

    private void DrawFlour(SpriteBatch b, Color light)
    {
        int flour = FlourLeft;
        double since = Age - _sackAt;
        float aside = since < 340 ? MathF.Sin((float)since * 0.06f) * (1f - (float)since / 340f) * Px : ShakeOf(Flour), swell = MathF.Round(SwellOf(Flour) * 1.4f);
        bool isLow = flour < 10;
        Rectangle sack = isLow ? KitchenArt.SackLow : KitchenArt.Sack;
        Vector2 corner = Whole(Spot(192f, isLow ? 116f : 102f) + new Vector2(aside, 0f));
        b.Draw(KitchenArt.Bits, corner + new Vector2(1.5f, 1f) * Px, sack, Color.Black * 0.24f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(KitchenArt.Bits, corner - new Vector2(0f, swell * Px), sack, light, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawCount(b, Math.Min(flour, 999), new Vector2(corner.X + 16.5f * Px, Spot(0f, (isLow ? 134f : 128f) - swell).Y), Px, flour > 0 ? Color.White : new Color(255, 130, 116));

        // how many of them
        PutThing(b, KitchenArt.Minus, 129.5f, 157.5f, SwellOf(Fewer), ShakeOf(Fewer));
        PutThing(b, KitchenArt.Plus, 164.5f, 157.5f, SwellOf(More), ShakeOf(More));
        PutThing(b, KitchenArt.Portions, 147f, 157.5f, 0f);
        float pop = 1f - (float)Math.Clamp((Age - _countAt) / 170, 0, 1);
        DrawCount(b, _count, Spot(147f, 157.5f - MathF.Round(2f * pop)), Px, Most > 0 ? Color.Lerp(Color.White, Gold, pop) : new Color(206, 190, 180));
    }

    /// <summary>The blackboard: the dish as it will be, its name, and what it gives.</summary>
    private void DrawBoard(SpriteBatch b)
    {
        if (_picture == null)
            return;
        // from the frame upwards: what it gives, its name and, on top of them, the dish. In a small window the letters are larger
        // and push it up; when there is no room for everything, what it gives is only told by the paper
        const float highest = 60f, lowest = 138.5f, factsAt = 134f, factsTop = 129.5f, brim = 3.5f, tail = 1.2f;
        CloudText name = Words(_dishName, 78);
        float above = name.Height / Px / 2f, below = above + tail;
        bool hasFacts = DishPicture.Tall - _picture.Top + above + below + lowest - factsTop <= lowest - highest + 0.7f;
        float nameAt = hasFacts ? Math.Min(123.5f, factsTop - below) : Math.Min(128f, lowest - below);
        float foot = Math.Max(highest + DishPicture.Foot.Y - _picture.Top, Math.Min(113f, MathF.Floor(nameAt - above - brim)));

        float swell = MathF.Round(SwellOf(Board)), drawn = (float)Math.Clamp((Age - _drawnAt) / 320, 0, 1), dust = 1f - (float)Math.Clamp((Age - _drawnAt) / 520, 0, 1);
        _picture.Draw(b, Spot(273f, foot - swell), Px, Color.White * drawn);
        if (dust > 0f)
        {
            // it has just been wiped
            for (int i = 0; i < 16; i++)
                Fill(b, 236f + SkyCanvas.Dice(i, 1, 4) * 74f, 66f + SkyCanvas.Dice(i, 2, 4) * 56f + (1f - dust) * 12f, 1f, 1f, ChalkInk * (0.7f * dust));
        }

        name.Draw(b, Spot(273f, nameAt), ChalkInk * drawn);
        if (!hasFacts)
            return;
        (string gold, string energy, string risk) = _facts;
        float y = factsAt, icon = 9f * Px;
        CloudText? coin = gold.Length == 0 ? null : Words(gold, 60), bolt = energy.Length == 0 ? null : Words(energy, 60);
        CloudText fire = Words(risk, 60);
        // the more they say, the closer they stand
        int gaps = (coin == null ? 0 : 1) + (bolt == null ? 0 : 1);
        float bare = (gaps + 1) * icon + fire.Width + (coin?.Width ?? 0f) + (bolt?.Width ?? 0f), air = Math.Clamp((78f * Px - bare) / (2f * gaps + 1f), 0.5f * Px, 1.5f * Px), wide = bare + (gaps + 1) * air;
        float gap = gaps == 0 ? 0f : Math.Clamp((78f * Px - wide) / gaps, Px, 5f * Px), x = Spot(273f, 0f).X - (wide + gaps * gap) / 2f;
        Fact(KitchenArt.ChalkCoin, coin);
        Fact(KitchenArt.ChalkBolt, bolt);
        Fact(KitchenArt.ChalkFire, fire);

        void Fact(Rectangle piece, CloudText? words)
        {
            if (words == null)
                return;
            b.Draw(KitchenArt.Bits, Whole(new Vector2(x, Spot(0f, y).Y - icon / 2f)), piece, Color.White * drawn, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            words.Draw(b, new Vector2(x + icon + air + words.Width / 2f, Spot(0f, y).Y), ChalkInk * drawn);
            x += icon + air + words.Width + gap;
        }
    }

    /// <summary>The plaque that starts everything, between two flames that are lit when there is enough to cook with.</summary>
    private void DrawCookIt(SpriteBatch b, float age)
    {
        Rectangle box = BoxOf(CookIt);
        float swell = SwellOf(CookIt);
        bool isReady = _picked[0] != null && Most > 0;
        var middle = new Vector2(box.Center.X, box.Center.Y - swell * Px);
        if (isReady && _act == Act.Choosing)
            DuoInk.Soft(b, middle, 130f * Px, 46f * Px, Gold, 0.22f + 0.12f * MathF.Sin(age * 0.005f) + 0.2f * swell);
        DrawPiece(b, Tools, PlaquePiece, Whole(middle), Px, swell * Px);
        middle.Y -= swell * Px * 0.5f;
        for (int side = -1; side <= 1; side += 2)
        {
            Rectangle flame = KitchenArt.Wick[(int)(age / 120f + side + 1f) % KitchenArt.Wick.Length];
            b.Draw(KitchenArt.Bits, Whole(middle + new Vector2(side * 38f, -1f) * Px), flame, isReady ? Color.White : new Color(96, 62, 56) * 0.55f, 0f, new Vector2(4.5f, 7f), Px, side < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 1f);
        }
        DrawLarge(b, _cookText, middle, 1.4f, 62, 18, isReady ? Color.Lerp(Carved, new Color(255, 222, 120), swell) : new Color(226, 196, 160), CarvedEdge);
    }

    // ------------------------------------------------------------------ the work of the hands
    private void DrawWorks(SpriteBatch b)
    {
        if (_chop is { Exit: < 1f } && IsSeen(300f, 280f))
            _chop.Draw(b, WorkArt.Sheet);
        _work?.Draw(b, WorkArt.Sheet);
        foreach (Falling fall in _falling)
        {
            if (Age < fall.Since)
            {
                // still on the board
                DrawChunk(b, fall.Bit, fall.Bit.At, 0);
                continue;
            }
            float t = (float)Math.Clamp((Age - fall.Since) / FallMs, 0, 1);
            Vector2 at = Vector2.Lerp(fall.Bit.At, fall.To, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 46f);
            DrawChunk(b, fall.Bit, at, (int)(t * 6f));
        }
    }

    private void DrawChunk(SpriteBatch b, KitchenWork.Bit bit, Vector2 at, int quarters) =>
        b.Draw(bit.Food.Pieces, Whole(Spot(at.X, at.Y)), Morsel.Piece(bit.Which), Color.White, (quarters & 3) * MathF.PI / 2f, new Vector2(Morsel.ChunkSide / 2f), Px, SpriteEffects.None, 1f);

    /// <summary>What is in the hand, and what is on its way.</summary>
    private void DrawHand(SpriteBatch b)
    {
        float larger = MathF.Floor(Px * 1.5f);
        foreach (Flight flight in _flights)
        {
            float t = (float)Math.Clamp((Age - flight.Since) / FlyMs, 0, 1);
            DrawItem(b, flight.Item, Vector2.Lerp(flight.From, flight.To, Ease(t)) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 14f * Px), flight.Lands == Nothing && t > 0.6f ? Px : larger);
        }
        if (IsCarried && Grabbed is { } held)
            DrawItemUp(b, held, new Vector2(Mouse.X, Mouse.Y) + new Vector2(2f, 3f) * Px, larger, 3f * Px);
    }

    // ------------------------------------------------------------------ the stars
    private const float StarFlyMs = 400f;

    private Vector2 HollowOf(int star)
    {
        Rectangle box = PlaqueBox;
        return new Vector2(box.Center.X, box.Center.Y) + new Vector2(MathF.Round((star - (_steps - 1) / 2f) * Math.Min(15f, 80f / Math.Max(1, _steps))), 0f) * Px;
    }

    /// <summary>It comes down when there is something to do, and goes up again when all its stars have gone into the dish.</summary>
    private Rectangle PlaqueBox
    {
        get
        {
            float seen = _act switch
            {
                Act.Boarding => Ease((float)Math.Clamp((Since - 200) / 320, 0, 1)),
                Act.Cutting or Act.Cooking or Act.ToTable => 1f,
                Act.Serving => 1f - Ease((float)Math.Clamp((Since - StarsEnd) / 300, 0, 1)),
                _ => 0f,
            };
            Rectangle box = Pane(6, 3, 94, 20);
            box.Y -= (int)((1f - seen) * (box.Bottom + 4 * Px));
            return box;
        }
    }

    /// <summary>The plaque keeps one star for every step; when the dish is served they all go into it.</summary>
    private void DrawPlaque(SpriteBatch b)
    {
        if (_act is not (Act.Boarding or Act.Cutting or Act.Cooking or Act.ToTable or Act.Serving))
            return;
        Rectangle box = PlaqueBox;
        DrawPiece(b, Tools, PlaquePiece, new Vector2(box.Center.X, box.Center.Y), Px);
        for (int i = 0; i < _steps; i++)
        {
            Vector2 slot = HollowOf(i);
            Star(0, slot, 1f);
            if (i >= _stars.Count)
                continue;
            (float how, Vector2 at, double when) = _stars[i];
            int star = StarOf(how);
            if (star == 0)
                continue;
            double since = Age - when;
            float come = (float)Math.Clamp(since / StarFlyMs, 0, 1), go = _act == Act.Serving ? (float)Math.Clamp((Since - StarGoAt(i)) / StarGoMs, 0, 1) : 0f;
            if (go >= 1f)
                continue;
            if (go > 0f)
            {
                Star(star, Vector2.Lerp(slot, Spot(TableX, DishRow - 40f), go * go) - new Vector2(0f, MathF.Sin(go * MathF.PI) * 30f * Px), 1f + 0.4f * go);
                continue;
            }
            // it flies from the work to its hollow, and falls into place
            float pop = (float)Math.Clamp((since - StarFlyMs) / 180, 0, 1);
            Star(star, come < 1f ? Vector2.Lerp(Spot(at.X, at.Y), slot, Ease(come)) - new Vector2(0f, MathF.Sin(come * MathF.PI) * 18f * Px) : slot, come < 1f ? 0.5f + 0.9f * come : 1.4f - 0.4f * Ease(pop));
        }

        if (_act is Act.Cutting or Act.Cooking)
        {
            Rectangle skip = BoxOf(Skip);
            float swell = SwellOf(Skip);
            DrawPiece(b, WorkArt.Sheet, WorkArt.SkipSign, new Vector2(skip.Center.X + 2f * swell * Px, skip.Center.Y), Px, (0.5f + swell) * Px);
        }

        void Star(int which, Vector2 at, float size)
        {
            Rectangle look = WorkArt.Stars[which];
            b.Draw(WorkArt.Sheet, Whole(at), look, Color.White, 0f, new Vector2(look.Width / 2f, look.Height / 2f), Px * size, SpriteEffects.None, 1f);
        }
    }
}
