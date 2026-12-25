using System;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Duo;

/// <summary>
/// The moment before a strike: the screen goes dark, a band of color comes in from each side with one of the two faces on it,
/// and the name of the strike slams letter by letter between them. It lasts a second and a half the first time of the day and
/// half of that afterwards, and any key goes past it.
/// </summary>
internal sealed class DuoCutIn : IClickableMenu
{
    private const float Slope = 0.105f;
    private const double WholeMs = 1650, BandMs = 230, SecondBandMs = 190, LettersMs = 430, LetterMs = 34, LeaveMs = 210;

    private readonly DuoArt _art;
    private readonly NPC _who;
    private readonly Action _then;
    private readonly bool _full;
    private readonly double _pace;
    private readonly DuoFace.Art? _hers, _mine;
    private readonly string[] _letters;
    private readonly string _over;

    private Texture2D? _upper, _lower, _herSticker, _mySticker;
    private Point _paintedFor;
    private int _portraitZoom = 5, _slammed, _dot = 4;              // the side of a square of the bands
    private float _larger = 1.7f, _sunk, _grown = 1f;               // and how much larger than usual everything is
    private CloudText? _with;
    private double _age;
    private bool _done;

    /// <summary>Starts the scene. <paramref name="full"/> is the whole one; <paramref name="then"/> is what comes after it.</summary>
    internal DuoCutIn(DuoArt art, NPC who, DuoFace.Art? mine, bool full, bool shining, Action then)
        : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height)
    {
        _art = art;
        _who = who;
        _then = then;
        _full = full;
        _pace = full ? 1 : 1.85;
        _hers = DuoFace.OfNeighbor(who, art.Face, ModEntry.ModMonitor);
        _mine = mine;
        _letters = Split(art.Name);
        _over = I18n.Get(shining ? "duo.over.sky" : "duo.over", new { npcName = who.displayName ?? who.Name });
        Say("swordswipe", 700, 0.9f);
        Say("shwip", 700, 1f);
    }

    private static string[] Split(string name)
    {
        TextElementEnumerator each = StringInfo.GetTextElementEnumerator(name);
        var letters = new System.Collections.Generic.List<string>();
        while (each.MoveNext())
            letters.Add(each.GetTextElement());
        return letters.ToArray();
    }

    private static void Say(string cue, int pitch, float volume)
    {
        if (Game1.soundBank?.Exists(cue) == true && Game1.playSound(cue, pitch, out ICue sound))
            sound.Volume = volume;
    }

    // ------------------------------------------------------------------ time
    public override void update(GameTime time)
    {
        base.update(time);
        double before = _age;
        _age += time.ElapsedGameTime.TotalMilliseconds * _pace;
        if (before < SecondBandMs && _age >= SecondBandMs)
            Say("shwip", 1250, 1f);
        int slammed = Math.Clamp((int)((_age - LettersMs - 90) / LetterMs) + 1, 0, _letters.Length);
        if (slammed > _slammed)
        {
            if (_slammed == 0 || slammed == _letters.Length)
                Say("clubhit", slammed == _letters.Length ? 700 : 1200, 1f);
            else if (slammed % 3 == 0)
                Say("drumkit6", 1000 + slammed * 40, 0.7f);
            _slammed = slammed;
        }
        if (_age >= WholeMs)
            Finish();
    }

    /// <summary>The world goes on, and the strike begins.</summary>
    private void Finish()
    {
        if (_done)
            return;
        _done = true;
        Say("crit", 900, 1f);
        exitThisMenuNoSound();
        _then();
    }

    private void Hurry()
    {
        if (_age > 260)
            _age = Math.Max(_age, WholeMs - LeaveMs);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true) => Hurry();
    public override void receiveRightClick(int x, int y, bool playSound = true) => Hurry();
    public override void receiveKeyPress(Keys key) => Hurry();
    public override void receiveGamePadButton(Buttons button) => Hurry();
    public override bool readyToClose() => false;           // nothing but its own end closes it
    public override bool overrideSnappyMenuCursorMovementBan() => true;

    protected override void cleanupBeforeExit()
    {
        base.cleanupBeforeExit();
        foreach (Texture2D? texture in new[] { _upper, _lower, _herSticker, _mySticker })
            texture?.Dispose();
        _upper = _lower = _herSticker = _mySticker = null;
    }

    // ------------------------------------------------------------------ painting
    private void Prepare(int wide, int tall)
    {
        if (_upper is { IsDisposed: false } && _paintedFor == new Point(wide, tall))
            return;
        _upper?.Dispose();
        _lower?.Dispose();
        _herSticker?.Dispose();
        _mySticker?.Dispose();
        _paintedFor = new Point(wide, tall);
        _grown = Math.Max(1f, Math.Min(wide / 1280f, tall / 720f));
        _portraitZoom = tall < 660 ? 4 : (int)(5f * _grown);
        _dot = (int)(4f * _grown);
        _with = null;
        int columns = wide / _dot + 70, rows = (int)(tall * 0.285f / _dot);
        _upper = PaintBand(columns, rows, _art.Light, _art.Deep, 3, toRight: false);
        (Color light, Color deep) = MyColors();
        _lower = PaintBand(columns, rows, light, deep, 8, toRight: true);
        if (_hers is { } hers)
            _herSticker = DuoFace.Sticker(hers, 61, Slope, SkyCanvas.Shade(_art.Deep, 0.6f));
        if (_mine is { } mine)
            _mySticker = DuoFace.Sticker(mine, DuoFace.FarmerRows, Slope, SkyCanvas.Shade(deep, 0.6f));

        // the letters as large as the screen allows
        for (_larger = 2.7f * _grown; _larger > 0.9f; _larger -= 0.1f * _grown)
        {
            if (DuoInk.Letters(null, _art.Name, 0, 0, _larger, Color.White, Color.Black) <= wide * 0.74f)
                break;
        }
    }

    /// <summary>The farmer is painted finer than a portrait: this many pixels of the screen for each of theirs.</summary>
    private float FarmerZoom => MathF.Round(_portraitZoom * 2.4f) / 4f;

    /// <summary>The band of the farmer: gold when the one of the neighbor is cold, blue when it is warm.</summary>
    private (Color Light, Color Deep) MyColors() => _art.Light.B > _art.Light.R + 8
        ? (new Color(255, 206, 96), new Color(124, 56, 30))
        : (new Color(120, 200, 255), new Color(26, 50, 118));

    /// <summary>
    /// A strip that goes up to the right, with the look of a printed comic: a shade from its dark side to its light one, long
    /// scratches, and dots that grow towards the light.
    /// </summary>
    private static Texture2D PaintBand(int columns, int rows, Color light, Color deep, int seed, bool toRight)
    {
        int rise = (int)MathF.Ceiling(columns * Slope);
        var c = new SkyCanvas(columns, rows + rise);
        Color middle = Color.Lerp(deep, light, 0.42f), pale = Color.Lerp(light, Color.White, 0.55f), ink = SkyCanvas.Shade(deep, 0.35f);
        for (int x = 0; x < columns; x++)
        {
            int top = (int)MathF.Round((columns - 1 - x) * Slope);
            float across = toRight ? 1f - x / (float)columns : x / (float)columns;
            for (int y = 0; y < rows; y++)
            {
                float down = y / (float)(rows - 1), edge = Math.Min(down, 1f - down);
                float scratch = SkyCanvas.Noise(x / 38f, y * 0.9f, seed) * 0.62f + SkyCanvas.Noise(x / 11f, y * 0.9f, seed + 5) * 0.2f;
                float shade = Math.Clamp(0.16f + across * 0.62f + (scratch - 0.41f) * 0.75f - (0.5f - edge) * 0.18f, 0f, 1f);
                float step = SkyCanvas.Step(shade, 5, x, y);
                Color tone = step < 0.5f ? Color.Lerp(deep, middle, step * 2f) : Color.Lerp(middle, light, step * 2f - 1f);

                // the dots of the print: a grid turned a little, larger where there is more light
                float gx = (x * 0.94f + y * 0.34f) / 7f, gy = (y * 0.94f - x * 0.34f) / 7f;
                float dx = gx - MathF.Round(gx), dy = gy - MathF.Round(gy), dot = MathF.Sqrt(dx * dx + dy * dy);
                float size = 0.44f * Math.Clamp((across - 0.3f) * 1.35f, 0f, 1f) * (0.55f + 0.45f * down);
                if (dot < size)
                    tone = Color.Lerp(tone, pale, 0.4f);

                if (y < 1 || y > rows - 2)
                    tone = ink;
                else if (y < 3 || y > rows - 4)
                    tone = Color.White;
                else if (y < 5 || y > rows - 6)
                    tone = light;
                c.Put(x, top + y, tone);
            }
        }
        return c.Bake();
    }

    // ------------------------------------------------------------------ drawing
    private static float Part(double age, double from, double length) => (float)Math.Clamp((age - from) / length, 0, 1);

    /// <summary>It arrives fast, goes a little too far and comes back.</summary>
    private static float Slam(float t)
    {
        t -= 1f;
        return 1f + 2.4f * t * t * t + 1.4f * t * t;
    }

    public override void draw(SpriteBatch b)
    {
        int wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
        Prepare(wide, tall);
        float leave = Part(_age, WholeMs - LeaveMs, LeaveMs), gone = leave * leave;
        float dark = Part(_age, 0, 130) * (1f - gone * 0.1f);         // it goes away as dark as the strike begins

        b.Draw(Game1.staminaRect, new Rectangle(0, 0, wide, tall), SkyCanvas.Shade(_art.Deep, 0.42f) * (0.9f * dark));
        Speed(b, wide, tall, dark);

        float upperIn = Slam(Part(_age, 40, BandMs)), lowerIn = Slam(Part(_age, SecondBandMs, BandMs));
        float drift = (float)_age * 0.02f * _grown, rows = tall * 0.285f, foot = rows / 2f - 8f * _grown;
        // on a low screen everything goes down a little, so no head is cut by the edge
        float top = tall * 0.315f + foot - 0.2f * wide * Slope - (61 + DuoFace.Rim) * _portraitZoom;
        _sunk = Math.Max(0f, 6f - top);
        float upperMiddle = tall * 0.315f + _sunk, lowerMiddle = tall * 0.715f + _sunk;
        Band(b, _upper!, wide, upperMiddle, (1f - upperIn) * (wide + 300) - gone * (wide + 300));
        Band(b, _lower!, wide, lowerMiddle, -(1f - lowerIn) * (wide + 300) + gone * (wide + 300));

        // each face comes with its band, and goes on sliding a little
        float herX = wide * 0.7f + (1f - Slam(Part(_age, 90, BandMs + 60))) * (wide * 0.7f) - drift - gone * wide;
        float myX = wide * 0.3f - (1f - Slam(Part(_age, SecondBandMs + 50, BandMs + 60))) * (wide * 0.7f) + drift + gone * wide;
        Face(b, _herSticker, herX, wide, upperMiddle + foot, _portraitZoom, 61);
        Face(b, _mySticker, myX, wide, lowerMiddle + foot, FarmerZoom, DuoFace.FarmerRows);
        if (_herSticker == null && _who.Portrait != null)
        {
            // a portrait that cannot be read goes on as the game would draw it
            Rectangle source = Clouds.CloudMedallion.FaceOf(_who.Portrait, _art.Face);
            float zoom = 64f * _portraitZoom / source.Width;
            b.Draw(_who.Portrait, new Vector2(herX, upperMiddle + foot - 32f * _portraitZoom), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), zoom, SpriteEffects.None, 1f);
        }

        Seam(b, wide, tall, Part(_age, SecondBandMs + 60, 170) * (1f - leave));
        Words(b, wide, tall, gone);

        if (gone > 0f && Game1.options.screenFlash)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, wide, tall), Color.Lerp(_art.Light, Color.White, 0.5f) * (gone * DuoInk.Breath));
    }

    /// <summary>Long lines that fly behind the bands, the upper half one way and the lower half the other.</summary>
    private void Speed(SpriteBatch b, int wide, int tall, float strength)
    {
        for (int i = 0; i < 46; i++)
        {
            bool upper = i % 2 == 0;
            float length = (140f + 460f * SkyCanvas.Dice(i, 1, 71)) * _grown, run = wide + length * 2f, fast = (1.6f + 2.6f * SkyCanvas.Dice(i, 2, 71)) * _grown;
            float along = (SkyCanvas.Dice(i, 3, 71) * run + (float)_age * fast) % run - length;
            float x = upper ? wide - along - length : along, y = SkyCanvas.Dice(i, 4, 71) * tall * 0.52f + (upper ? 0f : tall * 0.5f);
            y -= (x + length / 2f - wide / 2f) * Slope;
            int thick = i % 5 == 0 ? 2 * _dot : _dot;
            b.Draw(Game1.staminaRect, new Vector2(x, y), null, (i % 3 == 0 ? Color.White : _art.Light) * (strength * (0.1f + 0.2f * SkyCanvas.Dice(i, 5, 71))), -MathF.Atan(Slope), Vector2.Zero, new Vector2(length, thick), SpriteEffects.None, 1f);
        }
    }

    private void Band(SpriteBatch b, Texture2D band, int wide, float middle, float slide)
    {
        // it follows its own slope when it slides
        var at = new Vector2(wide / 2f + slide, middle - slide * Slope);
        b.Draw(band, new Vector2(MathF.Round(at.X + 2f * _dot), MathF.Round(at.Y + 3f * _dot)), null, Color.Black * 0.35f, 0f, new Vector2(band.Width / 2f, band.Height / 2f), _dot, SpriteEffects.None, 1f);
        b.Draw(band, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), null, Color.White, 0f, new Vector2(band.Width / 2f, band.Height / 2f), _dot, SpriteEffects.None, 1f);
    }

    /// <summary>A sticker by its middle, standing on the lower edge of its band.</summary>
    private static void Face(SpriteBatch b, Texture2D? sticker, float x, int wide, float floor, float zoom, int kept)
    {
        if (sticker == null)
            return;
        float low = floor - (x - wide / 2f) * Slope;
        var corner = new Vector2(MathF.Round(x - sticker.Width * zoom / 2f), MathF.Round(low - (kept + DuoFace.Rim) * zoom));
        b.Draw(sticker, corner, null, Color.White, 0f, Vector2.Zero, zoom, SpriteEffects.None, 1f);
    }

    /// <summary>The crack of light between the two bands.</summary>
    private void Seam(SpriteBatch b, int wide, int tall, float shown)
    {
        if (shown <= 0f)
            return;
        int seed = (int)(_age / 55);
        float reach = wide * 0.62f * shown;
        Vector2 At(float side) => new(wide / 2f + side * reach, tall * 0.515f + _sunk - side * reach * Slope);
        DuoInk.Lightning(b, At(-1f), At(1f), _art.Light, 0.95f, seed, 34f * _grown, _dot);
        DuoInk.Lightning(b, At(-1f), At(1f), Color.White, 0.5f, seed + 40, 18f * _grown, _dot);
    }

    private void Words(SpriteBatch b, int wide, int tall, float gone)
    {
        if (_age < LettersMs || gone > 0.6f)
            return;
        float whole = DuoInk.Letters(null, _art.Name, 0, 0, _larger, Color.White, Color.Black), x = (wide - whole) / 2f, high = DuoInk.LettersHeight("A", _larger);
        float strength = 1f - gone * 1.6f;
        Color edge = SkyCanvas.Shade(_art.Deep, 0.38f);
        string before = string.Empty;
        for (int i = 0; i < _letters.Length; i++)
        {
            float t = Part(_age, LettersMs + i * LetterMs, 130);
            string letter = _letters[i];
            float left = x + (before.Length == 0 ? 0f : DuoInk.Letters(null, before, 0, 0, _larger, Color.White, Color.Black));
            before += letter;
            if (t <= 0f || letter == " ")
                continue;
            // from very large to its size, and a small bounce of the ones that are already there
            float size = _larger * (1f + 1.3f * (1f - t) * (1f - t)), beat = MathF.Max(0f, 1f - MathF.Abs((float)(_age - LettersMs - i * LetterMs - 190) / 70f)) * 5f * _grown;
            float middle = left + DuoInk.Letters(null, letter, 0, 0, _larger, Color.White, Color.Black) / 2f, own = DuoInk.Letters(null, letter, 0, 0, size, Color.White, Color.Black);
            float y = tall * 0.515f + _sunk - (middle - wide / 2f) * Slope - DuoInk.LettersHeight("A", size) / 2f - beat;
            Color tone = Color.Lerp(Color.White, _art.Light, 0.18f + 0.3f * (i % 2));
            DuoInk.Letters(b, letter, (int)(middle - own / 2f), (int)y, size, tone * strength, edge * (strength * Math.Min(1f, t * 1.6f)), whole: _art.Name);
        }

        // above, in small letters, who it is with
        float over = Part(_age, LettersMs + 120, 200) * strength;
        if (over <= 0f)
            return;
        CloudText small = _with ??= CloudText.InRoom(_over, 100000, _dot);
        float center = x + small.Width / 2f + 6f * _grown, line = tall * 0.515f + _sunk - (center - wide / 2f) * Slope - high / 2f - 14f * _grown;
        int above = (int)(small.Height + 18f * _grown);
        var plate = new Rectangle((int)(center - small.Width / 2f - 14f * _grown), (int)line - above, (int)(small.Width + 28f * _grown), above);
        b.Draw(Game1.staminaRect, plate, edge * (0.92f * over));
        b.Draw(Game1.staminaRect, new Rectangle(plate.X, plate.Bottom, plate.Width, _dot), _art.Light * over);
        small.Draw(b, new Vector2(plate.X + plate.Width / 2f, plate.Y + plate.Height / 2f), Color.White * over);
    }
}
