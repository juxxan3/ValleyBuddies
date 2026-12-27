using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// How the workshop is drawn, from the farthest to the nearest: the valley of this very hour through the window, the room,
/// what hangs on its wall, what stands on its floor with the last piece you made on it, the people, and the light.
/// </summary>
internal sealed partial class ShopRoom
{
    private const double CuckooMs = 1500, DiveMs = 190, ReturnMs = 340;

    /// <summary>How much the magnifying glass grows when it comes near.</summary>
    private const float NearLens = 1.5f;

    private static readonly Color Gold = new(255, 214, 96), LampLight = new(255, 190, 104), FireLight = new(255, 138, 56), NightVeil = new(12, 10, 44);
    private static readonly int[] Lamps = { 53, 202, 276, 410 };

    /// <summary>Where the painter left each thing: its corner and its piece. What is painted in the room itself has none.</summary>
    private static readonly (Point Corner, Rectangle Piece)[] Bodies =
    {
        (new(9, 36), ShopArt.Arch), (new(57, 54), ShopArt.Form), (new(104, 68), ShopArt.Sewing), (new(131, 30), Rectangle.Empty), (new(172, 68), ShopArt.Block), (new(206, 8), ShopArt.Window),
        (new(212, 83), ShopArt.Cobbler), (new(282, 60), ShopArt.Loom), (new(282, 5), ShopArt.Toys), (new(352, 71), ShopArt.Jeweller), (new(352, 12), ShopArt.Orders), (new(414, 45), ShopArt.Oven),
        (new(486, 74), ShopArt.Stove), (new(134, 118), ShopArt.Lectern), (new(3, 128), ShopArt.Counter), (new(184, 30), Rectangle.Empty),
    };

    /// <summary>Where a master hangs the medal of each trade, from the corner of its thing.</summary>
    private static readonly Point[] Medals =
    {
        default, new(27, 44), new(2, 35), new(30, 4), new(8, 40), new(59, 72), new(44, 22), new(50, 2), new(2, 40), new(3, 33), default, new(3, 46), new(38, 14), default, default, default,
    };

    private Matrix _view = Matrix.Identity;
    private int _sky, _season, _songs;
    private float _night;
    private bool _isRaining, _isSnowing, _isStormy;
    private Texture2D? _magnified;

    // ------------------------------------------------------------------ what is outside
    /// <summary>The hour, the weather and the season on the other side of the wall.</summary>
    private void LookOutside() => (_sky, _season, _night, _isRaining, _isSnowing, _isStormy) = Outside.Look();

    // ------------------------------------------------------------------ small tools
    private static void Begin(SpriteBatch b, Matrix view) => b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null, null, view);

    /// <summary>A piece by its corner.</summary>
    private void DrawBit(SpriteBatch b, Rectangle piece, float x, float y, Color? tint = null, SpriteEffects flip = SpriteEffects.None) =>
        b.Draw(ShopArt.Bits, Whole(Spot(x, y)), piece, tint ?? Color.White, 0f, Vector2.Zero, Px, flip, 1f);

    /// <summary>A piece by its middle, that turns or stretches.</summary>
    private void DrawTurned(SpriteBatch b, Texture2D sheet, Rectangle piece, Vector2 middle, Vector2 stretch, float turn = 0f, Color? tint = null, SpriteEffects flip = SpriteEffects.None) =>
        b.Draw(sheet, middle, piece, tint ?? Color.White, turn, new Vector2(piece.Width / 2f, piece.Height / 2f), stretch * Px, flip, 1f);

    /// <summary>The same as <see cref="PaintedRoom.ShakeOf"/>, in squares of the room.</summary>
    private float NudgeOf(int id) => MathF.Round(2f * ShakeOf(id) / Px);

    /// <summary>How strong the light around what is pointed at is right now.</summary>
    private float GlowOf(int id) => SwellOf(id) * (0.78f + 0.22f * MathF.Sin((float)Age * 0.0065f));

    /// <summary>One of the things of the room, with the light around it when it is pointed at.</summary>
    private Vector2 DrawBody(SpriteBatch b, int id)
    {
        const int around = 14;
        (Point corner, Rectangle piece) = Bodies[id];
        float x = corner.X + NudgeOf(id), glow = GlowOf(id);
        if (glow > 0.01f)
            b.Draw(ShopArt.Rims, Whole(Spot(x - around, corner.Y - around)), new Rectangle(piece.X - around, piece.Y - around, piece.Width + 2 * around, piece.Height + 2 * around), Gold * glow, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawBit(b, piece, x, corner.Y);
        return new Vector2(x, corner.Y);
    }

    private void DrawMedal(SpriteBatch b, int id, Vector2 corner)
    {
        if (_levels[id] < CraftsModule.MaxLevel)
            return;
        Point at = Medals[id];
        DrawBit(b, ShopArt.Medal, corner.X + at.X, corner.Y + at.Y);
        float shine = (float)((Age + id * 710) % 5200 / 460);
        if (shine < 1f)
            DrawTurned(b, WorkArt.Sheet, WorkArt.Glints[Math.Min(3, (int)(shine * 4f))], Spot(corner.X + at.X + 7f, corner.Y + at.Y + 13f), Vector2.One);
    }

    /// <summary>The eyes go into a thing, or come back from it.</summary>
    private Matrix ViewNow()
    {
        if (_divesAt == Nothing)
            return Matrix.Identity;
        float near;
        if (_isDiving)
        {
            float t = (float)Math.Clamp((Age - _diveSince) / DiveMs, 0, 1);
            near = 1f + 1.3f * t * t;
        }
        else
        {
            float t = 1f - (float)Math.Clamp(Age / ReturnMs, 0, 1);
            if (t <= 0f)
            {
                _divesAt = Nothing;
                return Matrix.Identity;
            }
            near = 1f + 0.8f * t * t;
        }
        Point to = BoxOf(_divesAt).Center;
        return Matrix.CreateTranslation(-to.X, -to.Y, 0f) * Matrix.CreateScale(near, near, 1f) * Matrix.CreateTranslation(to.X, to.Y, 0f);
    }

    // ------------------------------------------------------------------ everything
    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        _view = ViewNow();
        bool isNear = _view != Matrix.Identity;
        if (isNear)
        {
            b.End();
            Begin(b, _view);
        }
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawValley(b, age);
        b.Draw(ShopArt.Room, Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawClock(b);
        DrawArch(b);
        DrawToys(b, age);
        DrawOrders(b, age);
        DrawWindow(b, age);
        DrawKite(b, age);
        DrawOven(b, age);
        DrawLoom(b, age);
        DrawForm(b, age);
        DrawSewing(b, age);
        DrawBlock(b, age);
        DrawCobbler(b, age);
        DrawJeweller(b, age);
        DrawStove(b, age);
        DrawNap(b, _pet, PetSpot);
        DrawSunbeam(b, age);
        DrawPeople(b);
        DrawLectern(b, age);
        DrawCounter(b, age);
        DrawLight(b, age);
        if (isNear)
        {
            b.End();
            Begin(b, Matrix.Identity);
        }

        DrawSparks(b);
        if (!isNear)
        {
            DrawTitle(b);
            Rectangle label = DrawLabel(b);
            DrawNotes(b, label);
        }
        Rectangle close = BoxOf(Close);
        DrawPiece(b, Game1.mouseCursors, new Rectangle(337, 494, 12, 12), new Vector2(close.Center.X, close.Center.Y), Px * (0.95f + 0.16f * SwellOf(Close)));
        DrawDark(b);
        drawMouse(b, false, Over is not (Nothing or Close) ? DevicePieces.GrabCursor : -1);
    }

    // ------------------------------------------------------------------ the valley through the window
    /// <summary>
    /// The sky of the hour, clouds, the hills of the season and what falls from above. It moves with you a little, as what is
    /// far away does, and the room is painted over it with a hole where the window is.
    /// </summary>
    private void DrawValley(SpriteBatch b, float age)
    {
        const float top = 9f;
        float left = 204f + Math.Clamp((_pan + Visible / 2f - 240f) * 0.06f, -8f, 6f), hills = 204f + (left - 204f) * 0.7f;
        bool isDark = _night > 0.9f, isGray = _sky == 4;
        Color air = isGray && isDark ? new Color(84, 92, 134) : Color.White;
        DrawBit(b, ShopArt.Skies[_sky], left, top, air);
        if (_sky == 3)
        {
            for (int i = 0; i < 9; i++)
            {
                float shine = MathF.Sin(age * 0.0016f * (1f + i * 0.13f) + i * 2.1f);
                if (shine > 0.2f)
                    Fill(b, left + SkyCanvas.Dice(i, 3, 8) * 70f, top + SkyCanvas.Dice(i, 4, 8) * 36f, 1f, 1f, DuoInk.Glow(Color.White, shine * 0.9f));
            }
        }
        Color puff = _sky switch { 0 => new Color(255, 214, 204), 2 => new Color(255, 186, 150), 3 => new Color(84, 96, 150), 4 => isDark ? new Color(96, 104, 142) : new Color(196, 206, 214), _ => Color.White };
        for (int i = 0; i < 3; i++)
        {
            float x = (age * 0.0012f * (1f + i * 0.4f) + i * 39f) % 102f - 27f;
            DrawBit(b, ShopArt.Cloud, left + x, top + 9f + i * 8f % 17f, puff * (_sky == 3 ? 0.55f : 0.9f));
        }

        Color ground = isDark ? new Color(70, 80, 142) : _sky switch { 0 => new Color(238, 214, 226), 2 => new Color(255, 206, 178), 4 => new Color(186, 196, 212), _ => Color.White };
        DrawBit(b, ShopArt.Hills[_season], hills, top, ground);
        if (_night > 0.4f)
        {
            // somebody is at home
            Fill(b, hills + 44f, top + 50f, 2f, 2f, new Color(255, 226, 140));
            Fill(b, hills + 47f, top + 51f, 3f, 4f, new Color(255, 190, 96));
        }
        for (int i = 0; i < 4; i++)
        {
            float t = (age / 3600f + i / 4f) % 1f, side = t < 0.4f ? 1f : 2f;
            Fill(b, hills + 51f + MathF.Round(MathF.Sin(t * 5f + i) * 1.4f + t * 6f), top + 40f - MathF.Round(t * 15f), side, side, new Color(236, 232, 240) * (0.75f * (1f - t)));
        }

        if (_isRaining)
        {
            Color drop = new Color(176, 206, 240) * 0.75f;
            for (int i = 0; i < 46; i++)
            {
                float t = (age / 420f + SkyCanvas.Dice(i, 1, 5)) % 1f;
                Fill(b, left - 6f + SkyCanvas.Dice(i, 2, 5) * 84f - t * 8f, top - 5f + t * 86f, 1f, 3f, drop);
            }
            float flash = _isStormy ? (age + 900f) % 7400f : 9999f;
            if (flash < 260f)
                Fill(b, left, top, 78f, 78f, DuoInk.Glow(Color.White, 0.6f * (1f - flash / 260f)));
        }
        else if (_isSnowing || _season is 0 or 2 && !isDark)
        {
            int many = _isSnowing ? 40 : 7;
            for (int i = 0; i < many; i++)
            {
                float t = (age / (_isSnowing ? 5200f : 8200f) * (0.8f + 0.5f * SkyCanvas.Dice(i, 3, 6)) + SkyCanvas.Dice(i, 1, 6)) % 1f;
                Fill(b, left + SkyCanvas.Dice(i, 2, 6) * 74f + MathF.Sin(t * 14f + i) * 3f, top - 2f + t * 80f, 1f, 1f, _isSnowing ? Color.White : _season == 0 ? new Color(255, 176, 200) : new Color(232, 128, 48));
            }
        }
        else if (_season == 1 && isDark)
        {
            for (int i = 0; i < 9; i++)
            {
                float shine = MathF.Sin(age * 0.002f + i * 2.4f);
                if (shine > 0f)
                    Fill(b, hills + SkyCanvas.Dice(i, 5, 7) * 70f + MathF.Sin(age * 0.0006f + i) * 4f, top + 54f + SkyCanvas.Dice(i, 6, 7) * 20f, 1f, 1f, DuoInk.Glow(new Color(214, 255, 120), shine));
            }
        }
    }

    // ------------------------------------------------------------------ on the wall
    private void DrawClock(SpriteBatch b)
    {
        Point middle = Bodies[Clock].Corner;
        int minutes = Game1.timeOfDay % 100;
        float hours = Game1.timeOfDay / 100 % 12 + minutes / 60f;
        Hand(minutes / 60f, 7f, new Color(96, 40, 44));
        Hand(hours / 12f, 4.5f, new Color(40, 20, 34));
        Fill(b, middle.X, middle.Y, 1f, 1f, Gold);
        if (GlowOf(Clock) is var glow and > 0.01f)
            DuoInk.Soft(b, Spot(middle.X + 0.5f, middle.Y + 0.5f), 44f * Px, 44f * Px, Gold, 0.5f * glow);

        void Hand(float turn, float length, Color color)
        {
            (float sin, float cos) = MathF.SinCos(turn * MathF.Tau);
            for (float r = 0f; r <= length; r += 0.5f)
                Fill(b, middle.X + MathF.Round(sin * r), middle.Y - MathF.Round(cos * r), 1f, 1f, color);
        }

        // the bird sings twice
        double since = Age - _cuckooAt;
        if (since is < 0 or > CuckooMs)
            return;
        float rise = MathF.Min((float)Math.Clamp(since / 150, 0, 1), (float)Math.Clamp((CuckooMs - since) / 150, 0, 1));
        bool isSinging = since is > 240 and < 470 or > 700 and < 960;
        if (isSinging && _songs < (since < 600 ? 1 : 2))
        {
            _songs++;
            HandWork.Say("flute", since < 600 ? 1500 : 1100, 0.9f);
        }
        int seen = (int)MathF.Round(11f * rise);
        if (seen > 0)
        {
            Rectangle bird = ShopArt.Cuckoo[isSinging ? 1 : 0];
            DrawBit(b, new Rectangle(bird.X, bird.Y, bird.Width, seen), middle.X - 8f, middle.Y - 12f - seen);
        }
    }

    /// <summary>The curtains of the fitting room open a little, and there is a mirror behind them.</summary>
    private void DrawArch(SpriteBatch b)
    {
        Vector2 at = DrawBody(b, Arch);
        float open = 0.08f + 0.02f * MathF.Sin((float)Age * 0.0011f) + 0.5f * SwellOf(Arch);
        Rectangle drape = ShopArt.Drape;
        var stretch = new Vector2(Px * (1f - open), Px);
        b.Draw(ShopArt.Bits, Whole(Spot(at.X + 3f, at.Y + 20f)), drape, Color.White, 0f, Vector2.Zero, stretch, SpriteEffects.None, 1f);
        b.Draw(ShopArt.Bits, Whole(Spot(at.X + 21f + drape.Width * open, at.Y + 20f)), drape, Color.White, 0f, Vector2.Zero, stretch, SpriteEffects.FlipHorizontally, 1f);
    }

    private void DrawToys(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Toys);
        if (_pieces.TryGetValue(Toys, out ShowPiece? toy))
        {
            // it jumps for joy
            float leap = SwellOf(Toys) * MathF.Abs(MathF.Sin(age * 0.0075f)), breath = MathF.Sin(age * 0.0022f) * 0.02f + 0.1f * SwellOf(Toys) * MathF.Cos(age * 0.015f);
            var stretch = new Vector2(1f - breath * 0.6f, 1f + breath);
            toy.Draw(b, Spot(at.X + 30f, at.Y + 45.5f - toy.Tall * stretch.Y / 2f - leap * 3f), Px, Color.White, 0f, GlowOf(Toys), stretch);
        }
        DrawMedal(b, Toys, at);
    }

    private void DrawOrders(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Orders);
        for (int i = 0; i < Math.Min(_notes, ShopArt.Notes.Length); i++)
        {
            Rectangle note = ShopArt.Notes[i];
            float turn = SwellOf(Orders) * MathF.Sin(age * 0.009f + i * 1.9f) * 0.09f + MathF.Sin(age * 0.0012f + i * 2f) * 0.012f;
            // they hang from their pin
            b.Draw(ShopArt.Bits, Spot(at.X + 6f + i * 15f + 7.5f, at.Y + 13f + (i == 1 ? 2f : 0f) + 2f), note, Color.White, turn, new Vector2(note.Width / 2f, 2f), Px, SpriteEffects.None, 1f);
        }
        // something new, or something that can already be answered
        if (_hasNews || _hasReady)
        {
            Vector2 over = Spot(at.X + 48f, at.Y + 6f + MathF.Sin(age * 0.0032f) * 1.5f);
            DrawPiece(b, WardrobeModule.Art(OrderBoard.BitsAsset), _hasReady ? OrderBoard.ReadyPiece : OrderPost.AlertPiece, over, Px, Px, MathF.Sin(age * 0.0021f) * 0.1f);
        }
    }

    private void DrawWindow(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Window);
        DrawBit(b, ShopArt.Lead, at.X + 15f, at.Y + 4f);
        if (_pieces.TryGetValue(Window, out ShowPiece? glass))
        {
            Vector2 middle = Spot(at.X + 34f, at.Y + 43f);
            glass.Draw(b, middle, 2f * Px, Color.White * (_night > 0.9f ? 0.8f : 0.88f));
            // the day comes through it, and a gleam runs over it when it is looked at
            float light = (1f - _night) * (0.10f + 0.03f * MathF.Sin(age * 0.0013f)) + 0.16f * GlowOf(Window);
            glass.Draw(b, middle, 2f * Px, DuoInk.Glow(Color.White, light));
            float run = age % 1500f / 1500f;
            if (SwellOf(Window) > 0.3f && run < 0.7f)
            {
                for (int i = 0; i < 22; i++)
                {
                    float y = at.Y + 13f + i * 2.8f, x = at.X + 10f + run * 80f - i * 0.9f;
                    float from = Math.Max(x, at.X + 18f), to = Math.Min(x + 7f, at.X + 50f);
                    if (to > from)
                        Fill(b, from, y, to - from, 2.8f, DuoInk.Glow(Color.White, 0.3f * SwellOf(Window)));
                }
            }
        }
        DrawBit(b, ShopArt.Pots, at.X + 4f, at.Y + 63f);
        DrawMedal(b, Window, at);
    }

    /// <summary>It hangs from the beam by its string, and there is always a little wind for it.</summary>
    private void DrawKite(SpriteBatch b, float age)
    {
        if (!_pieces.TryGetValue(Kite, out ShowPiece? kite))
            return;
        Point place = Bodies[Kite].Corner;
        float wild = SwellOf(Kite), turn = MathF.Sin(age * 0.0012f) * 0.05f + MathF.Sin(age * 0.007f) * 0.12f * wild;
        float x = place.X + NudgeOf(Kite) + MathF.Sin(age * 0.0009f) * 1.2f, y = place.Y + MathF.Sin(age * 0.0017f) * 1f - wild * 2f;
        (float sin, float cos) = MathF.SinCos(turn);
        var knot = new Vector2(x - sin * 13f, y + cos * 13f);

        // the tail, with its bows, and the string down to its reel
        Color cloth = new(214, 72, 72), line = new(250, 244, 226);
        for (int i = 0; i <= 26; i++)
        {
            float t = i / 26f, tx = knot.X + t * 6f + MathF.Sin(age * (0.0024f + 0.004f * wild) - t * 5f) * (2f + 3f * wild) * t, ty = knot.Y + t * 21f;
            Fill(b, MathF.Round(tx), MathF.Round(ty), 1f, 1f, line);
            if (i is not (9 or 17 or 25))
                continue;
            Fill(b, MathF.Round(tx) - 2f, MathF.Round(ty) - 1f, 2f, 2f, cloth);
            Fill(b, MathF.Round(tx) + 1f, MathF.Round(ty), 2f, 2f, cloth);
        }
        for (int i = 0; i <= 30; i++)
        {
            float t = i / 30f;
            Fill(b, MathF.Round(MathHelper.Lerp(x - 2f, 115f, t) - MathF.Sin(t * MathF.PI) * 5f), MathF.Round(MathHelper.Lerp(y + 2f, 50f, t)), 1f, 1f, line * 0.8f);
        }
        DrawBit(b, ShopArt.Reel, 108f, 47f);
        kite.Draw(b, Spot(x, y), 2f * Px, Color.White, turn, GlowOf(Kite));
        DrawMedal(b, Kite, new Vector2(112f, 10f));
    }

    // ------------------------------------------------------------------ on the floor
    /// <summary>The mannequin turns on its foot to show what it wears.</summary>
    private void DrawForm(SpriteBatch b, float age)
    {
        const int bust = 46;
        const double every = 2600;
        (Point corner, Rectangle piece) = Bodies[Form];
        float glow = GlowOf(Form), x = corner.X + NudgeOf(Form);
        // a whole turn while it is looked at, always from the front
        float since = (float)((Age - _overSince) % every / 900), narrow = Over == Form && since < 1f ? MathF.Abs(MathF.Cos(since * MathF.Tau)) : 1f;
        var stretch = new Vector2(Math.Max(0.12f, narrow), 1f);
        if (glow > 0.01f && narrow > 0.97f)
            b.Draw(ShopArt.Rims, Whole(Spot(x - 14f, corner.Y - 14f)), new Rectangle(piece.X - 14, piece.Y - 14, piece.Width + 28, piece.Height + 28), Gold * glow, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawBit(b, new Rectangle(piece.X, piece.Y + bust, piece.Width, piece.Height - bust), x, corner.Y + bust);
        DrawTurned(b, ShopArt.Bits, new Rectangle(piece.X, piece.Y, piece.Width, bust), Spot(x + piece.Width / 2f, corner.Y + bust / 2f), stretch);
        if (_pieces.TryGetValue(Form, out ShowPiece? shirt))
            shirt.Draw(b, Spot(x + piece.Width / 2f, corner.Y + 14f + shirt.Tall / 2f), Px, Color.White, 0f, glow, stretch);
        DrawMedal(b, Form, new Vector2(x, corner.Y));
    }

    private void DrawSewing(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Sewing);
        bool isRunning = Over == Sewing && !IsLeaving;
        if (_pieces.TryGetValue(Sewing, out ShowPiece? pants))
        {
            float pull = isRunning ? MathF.Sin(age * 0.05f) * 0.4f : 0f;
            pants.Draw(b, Spot(at.X + 19f + pull, at.Y + 31f + pants.Tall / 2f), Px, Color.White, MathF.Sin(age * 0.0014f) * 0.012f, GlowOf(Sewing));
        }
        DrawBit(b, ShopArt.Wheel[isRunning ? (int)(age / 65f) & 1 : 0], at.X + 46f, at.Y + 16f);
        DrawBit(b, ShopArt.Needle, at.X + 11f, at.Y + 22f + (isRunning ? MathF.Round(MathF.Abs(MathF.Sin(age * 0.024f)) * 4f) : 0f));
        DrawMedal(b, Sewing, at);
    }

    /// <summary>The hat is taken off to say hello.</summary>
    private void DrawBlock(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Block);
        if (_pieces.TryGetValue(Block, out ShowPiece? hat))
        {
            float since = (float)((Age - _overSince) % 1900 / 620), lift = Over == Block && since < 1f ? MathF.Sin(since * MathF.PI) : 0f;
            // as large as on a head, and its edge goes a little below the top of the block
            float middle = at.Y + 7f - (hat.Filled.Bottom - hat.Tall / 2f) * 2f;
            hat.Draw(b, Spot(at.X + 14f + lift * 2f, middle - lift * 9f), 2f * Px, Color.White, lift * 0.22f, GlowOf(Block));
        }
        DrawMedal(b, Block, at);
    }

    /// <summary>The boots tap on the bench.</summary>
    private void DrawCobbler(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Cobbler);
        if (_pieces.TryGetValue(Cobbler, out ShowPiece? boots))
        {
            float tap = SwellOf(Cobbler) * MathF.Abs(MathF.Sin(age * 0.011f));
            boots.Draw(b, Spot(at.X + 30f, at.Y + 22f - tap * 4f), Px, Color.White, MathF.Sin(age * 0.011f) * 0.07f * SwellOf(Cobbler), GlowOf(Cobbler));
        }
        DrawMedal(b, Cobbler, at);
    }

    private void DrawLoom(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Loom);
        if (_pieces.TryGetValue(Loom, out ShowPiece? rug))
            rug.Draw(b, Spot(at.X + 7f + rug.Wide / 2f, at.Y + 28f + rug.Tall / 2f), Px, Color.White, 0f, GlowOf(Loom) * 0.8f);
        // the shuttle rests on the cloth, and crosses the threads when it is looked at
        float way = Over == Loom ? 0.5f - 0.5f * MathF.Cos((float)(Age - _overSince) * 0.0042f) : 0f;
        DrawBit(b, ShopArt.Shuttle, at.X + 6f + way * 32f, at.Y + 21f);
        DrawMedal(b, Loom, at);
    }

    /// <summary>The magnifying glass comes nearer to us on its arm, over the ring, and there it is twice as large.</summary>
    private void DrawJeweller(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Jeweller);
        if (!_pieces.TryGetValue(Jeweller, out ShowPiece? ring))
            return;
        float near = Ease(SwellOf(Jeweller)), size = 1f + (NearLens - 1f) * near;
        ring.Draw(b, Spot(at.X + 22f, at.Y + 17f), Px, Color.White, 0f, GlowOf(Jeweller));
        Vector2 lens = Whole(Spot(at.X + 35f - 12f * near, at.Y + 10f + 2f * near));
        if (near > 0.3f)
        {
            _magnified ??= Magnify(ring);
            b.Draw(_magnified, lens, null, Color.White * Math.Clamp((near - 0.3f) * 4f, 0f, 1f), 0f, new Vector2(_magnified.Width / 2f, _magnified.Height / 2f), Px * size / NearLens, SpriteEffects.None, 1f);
        }
        DrawTurned(b, ShopArt.Bits, ShopArt.Loupe, lens, new Vector2(size));
        float blink = age % 2100f / 2100f;
        if (blink < 0.3f)
            CloudBits.Draw(b, CloudBit.Sparkle, Spot(at.X + 22f + ((int)(age / 2100f) * 5 % 7 - 3), at.Y + 13f), Color.White * MathF.Sin(blink / 0.3f * MathF.PI), Math.Max(2f, Px * 0.6f));
        DrawMedal(b, Jeweller, at);
    }

    /// <summary>The ring at twice its size, in a circle of velvet.</summary>
    private static Texture2D Magnify(ShowPiece ring)
    {
        const int side = 28;
        var from = new Color[ring.Wide * ring.Tall];
        ring.Texture.GetData(from);
        Point corner = ring.Filled.Center - new Point(side / 4, side / 4);
        var pixels = new Color[side * side];
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                float dx = x - side / 2f + 0.5f, dy = y - side / 2f + 0.5f;
                if (dx * dx + dy * dy > 190f)
                    continue;
                int u = corner.X + x / 2, v = corner.Y + y / 2;
                Color color = u >= 0 && v >= 0 && u < ring.Wide && v < ring.Tall ? from[v * ring.Wide + u] : Color.Transparent;
                pixels[y * side + x] = color.A < 40 ? ((x / 2 + y / 2) % 5 == 0 ? new Color(92, 74, 168) : new Color(74, 58, 146)) : color;
            }
        }
        return CraftRegistry.ToTexture(pixels, side, side);
    }

    private void DrawOven(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Oven);
        float hot = SwellOf(Oven);
        for (int i = 0; i < 4; i++)
        {
            Rectangle flame = WorkArt.Flames[((int)(age / 105f) + i * 3) & 3];
            float size = (i is 1 or 2 ? 0.95f : 0.72f) + 0.3f * hot;
            b.Draw(WorkArt.Sheet, Spot(at.X + 21f + i * 7f, at.Y + 57f), flame, Color.White * 0.95f, 0f, new Vector2(flame.Width / 2f, flame.Height), new Vector2(0.85f, size) * Px, SpriteEffects.None, 1f);
        }
        DrawBit(b, ShopArt.Peel, at.X + 19f, at.Y + 66f);
        if (_pieces.TryGetValue(Oven, out ShowPiece? treat))
        {
            treat.Draw(b, Spot(at.X + 31f, at.Y + 63f), Px, Color.White, 0f, GlowOf(Oven));
            Steam(b, age, at.X + 31f, at.Y + 54f, 0.3f + 0.25f * hot);
        }
        DrawMedal(b, Oven, at);
    }

    private void DrawStove(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Stove);
        float hot = SwellOf(Stove), beat = 0.6f + 0.4f * MathF.Sin(age * 0.009f) * MathF.Sin(age * 0.0041f);
        Fill(b, at.X + 13f, at.Y + 30f, 22f, 14f, new Color(150, 44, 20) * (0.5f + 0.4f * beat));
        for (int i = 0; i < 3; i++)
        {
            Rectangle flame = WorkArt.Flames[((int)(age / 100f) + i * 2) & 3];
            b.Draw(WorkArt.Sheet, Spot(at.X + 17f + i * 7f, at.Y + 44f), flame, Color.White * 0.95f, 0f, new Vector2(flame.Width / 2f, flame.Height), new Vector2(0.6f, 0.55f + 0.1f * hot) * Px, SpriteEffects.None, 1f);
        }
        DrawBit(b, ShopArt.Grate, at.X + 12f, at.Y + 29f);
        DrawBit(b, ShopArt.Pot, at.X + 9f, at.Y - 5f);
        // it is boiling: the lid dances
        float dance = hot * MathF.Abs(MathF.Sin(age * 0.02f)) * 2.4f;
        DrawTurned(b, ShopArt.Bits, ShopArt.Lid, Whole(Spot(at.X + 25f, at.Y - 2.5f - dance)), Vector2.One, hot * MathF.Sin(age * 0.02f) * 0.07f);
        Steam(b, age, at.X + 25f, at.Y - 9f, 0.4f + 0.6f * hot);
        DrawMedal(b, Stove, at);
    }

    private void Steam(SpriteBatch b, float age, float x, float y, float strength)
    {
        for (int i = 0; i < 3; i++)
        {
            float t = (age / 2300f + i / 3f) % 1f;
            Rectangle puff = WorkArt.Steam[Math.Min(3, (int)(t * 4f))];
            DrawTurned(b, WorkArt.Sheet, puff, Spot(x + MathF.Sin(t * 5f + i * 2f) * 3f + (i - 1) * 3f, y - t * 17f), new Vector2(0.55f + 0.3f * t), 0f, Color.White * (strength * 0.8f * MathF.Sin(t * MathF.PI)));
        }
    }

    // ------------------------------------------------------------------ in front of everybody
    private void DrawLectern(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Lectern);
        // the pages go by on their own
        int page = Over == Lectern ? (int)((Age - _overSince) / 110) % 9 : 0;
        DrawBit(b, ShopArt.Book[page < 4 ? page : 0], at.X, at.Y - 1f + MathF.Round(MathF.Sin(age * 0.003f) * 0.6f * SwellOf(Lectern)));
    }

    private void DrawCounter(SpriteBatch b, float age)
    {
        Vector2 at = DrawBody(b, Counter);
        if (_heldPiece == null)
            return;
        float size = _heldPiece.Wide > 30 ? 0.5f : 1f, lift = SwellOf(Counter) * (1.5f + MathF.Sin(age * 0.006f));
        _heldPiece.Draw(b, Spot(at.X + 15f, at.Y + 20.5f - _heldPiece.Tall * size / 2f - lift), size * Px, Color.White, 0f, GlowOf(Counter));
        // its price tag swings from a thread
        float turn = MathF.Sin(age * 0.003f) * (0.12f + 0.2f * SwellOf(Counter));
        b.Draw(ShopArt.Bits, Spot(at.X + 28f, at.Y + 12f), ShopArt.Tag, Color.White, turn, new Vector2(7f, 1f), Px, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ light
    /// <summary>The sun comes in through your glass and paints the floor with its colors, with dust floating in it.</summary>
    private void DrawSunbeam(SpriteBatch b, float age)
    {
        float day = (1f - _night) * (_isRaining || _isSnowing ? 0.35f : 1f);
        if (day < 0.06f)
            return;
        Color sun = _sky switch { 0 => new Color(255, 206, 180), 2 => new Color(255, 178, 110), _ => new Color(255, 244, 206) };
        for (int i = 0; i < 44; i++)
        {
            float t = i / 43f, y = 86f + i * 2f, x = 214f + t * 24f;
            Fill(b, x, y, 52f + t * 10f, 2f, DuoInk.Glow(sun, day * (0.10f - 0.055f * t)));
        }
        if (_pieces.TryGetValue(Window, out ShowPiece? glass))
        {
            // on the floor it is upside down, and its top is the nearest to us
            b.Draw(glass.Texture, Spot(268f, 157f), null, DuoInk.Glow(Color.White, 0.34f * day), 0f, new Vector2(glass.Wide / 2f, glass.Tall / 2f), new Vector2(2.4f, 0.85f) * Px, SpriteEffects.FlipVertically, 1f);
        }
        for (int i = 0; i < 14; i++)
        {
            float t = (age / 9000f + SkyCanvas.Dice(i, 1, 9)) % 1f, y = 168f - t * 90f, x = 216f + SkyCanvas.Dice(i, 2, 9) * 56f + (y - 86f) * 0.27f + MathF.Sin(age * 0.0008f + i) * 5f;
            Fill(b, x, y, 0.5f, 0.5f, DuoInk.Glow(sun, day * 0.8f * MathF.Sin(t * MathF.PI)));
        }
    }

    /// <summary>At night the room is dark, and what gives light, gives it.</summary>
    private void DrawLight(SpriteBatch b, float age)
    {
        if (_night > 0.01f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), NightVeil * (0.5f * _night));
        float lamps = 0.07f + 0.36f * _night;
        for (int i = 0; i < Lamps.Length; i++)
        {
            float beat = 1f + 0.05f * MathF.Sin(age * 0.004f + i * 2f) * MathF.Sin(age * 0.0023f + i);
            Vector2 lamp = Spot(Lamps[i] + 1f, 55f);
            DuoInk.Soft(b, lamp, 150f * Px, 150f * Px, LampLight, lamps * beat);
            DuoInk.Soft(b, lamp, 30f * Px, 30f * Px, LampLight, (0.2f + 0.35f * _night) * beat);
        }
        float fire = 0.8f + 0.2f * MathF.Sin(age * 0.008f) * MathF.Sin(age * 0.0037f + 1f);
        DuoInk.Soft(b, Spot(447f, 96f), 120f * Px, 96f * Px, FireLight, (0.10f + 0.30f * _night + 0.14f * SwellOf(Oven)) * fire);
        DuoInk.Soft(b, Spot(447f, 152f), 110f * Px, 40f * Px, FireLight, (0.05f + 0.20f * _night) * fire);
        DuoInk.Soft(b, Spot(512f, 112f), 70f * Px, 46f * Px, FireLight, (0.06f + 0.22f * _night + 0.1f * SwellOf(Stove)) * fire);
        if (_night > 0.9f && !_isRaining)
            DuoInk.Soft(b, Spot(246f, 60f), 120f * Px, 130f * Px, new Color(110, 140, 230), 0.2f);
    }
}
