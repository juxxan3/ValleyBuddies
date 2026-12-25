using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>What a work needs to know of the table it is done on.</summary>
internal sealed class Bench
{
    internal Bench(ICraftTrade trade, CraftDesign design, int side)
    {
        Trade = trade;
        Design = design;
        Side = side;
        Mold = trade.GetMold(design.Mold);
    }

    /// <summary>A table without a drawing on it: the ones of the kitchen.</summary>
    internal Bench()
    {
        Trade = null!;
        Design = null!;
        Mold = Array.Empty<Color>();
        Side = 1;
    }

    internal ICraftTrade Trade { get; }

    internal CraftDesign Design { get; }

    /// <summary>The cut of the piece; transparent is not cloth.</summary>
    internal Color[] Mold { get; }

    /// <summary>The side of one cell of the piece on the table, in squares of the art.</summary>
    internal int Side { get; }

    internal int Wide => Design.Width;

    internal int Tall => Design.Height;

    /// <summary>The finished texture and the part of it that is looked at.</summary>
    internal Texture2D Piece = null!;
    internal Rectangle View;

    /// <summary>The piece as it lies on the table, with its grain, square by square; its size is that of the cloth.</summary>
    internal Color[] Cloth = Array.Empty<Color>();

    // the window
    internal Vector2 Corner;
    internal int Px = 4;

    internal Vector2 Spot(float x, float y) => new(MathF.Round(Corner.X + x * Px), MathF.Round(Corner.Y + y * Px));

    internal Rectangle Box(float x, float y, float w, float h) => new((int)MathF.Round(Corner.X + x * Px), (int)MathF.Round(Corner.Y + y * Px), (int)MathF.Round(w * Px), (int)MathF.Round(h * Px));

    /// <summary>Little pieces that fly out of a point of the art.</summary>
    internal Action<Vector2, CloudBit, int, float, Color?, double> Burst = static (_, _, _, _, _, _) => { };

    internal bool IsCloth(int x, int y) => x >= 0 && y >= 0 && x < Wide && y < Tall && Mold[y * Wide + x].A != 0;

    /// <summary>The cells where there is cloth, without the empty ones around them.</summary>
    internal Rectangle Content()
    {
        int left = Wide, top = Tall, right = -1, bottom = -1;
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                if (IsCloth(x, y))
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        }
        return right < 0 ? new Rectangle(0, 0, Wide, Tall) : new Rectangle(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>The dyes of the piece, the one that covers most first; without paint, that of the bare material.</summary>
    internal List<Color> Dyes()
    {
        var counts = new int[CraftDesign.DyeCount];
        foreach (byte cell in Design.Cells)
            counts[cell]++;
        List<Color> dyes = Enumerable.Range(1, CraftDesign.DyeCount - 1).Where(i => counts[i] > 0).OrderByDescending(i => counts[i]).Select(i => Design.Dyes[i]).ToList();
        if (dyes.Count == 0)
            dyes.Add(new Color(236, 220, 190));
        return dyes;
    }

    /// <summary>The colors of the finished piece, cell by cell.</summary>
    internal Color[] Cells()
    {
        var cells = new Color[Wide * Tall];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = Mold[i].A == 0 ? Color.Transparent : Design.Cells[i] == 0 ? Mold[i] : CraftPaint.Shade(Design.Dyes[Design.Cells[i]], Mold[i]);
        return cells;
    }

    internal static float LightOf(Color color) => (color.R * .3f + color.G * .59f + color.B * .11f) / 255f;

    /// <summary>A thread that can be seen on this piece: one of its own dyes if it stands out, cream or plum if not.</summary>
    internal Color Thread()
    {
        List<Color> dyes = Dyes();
        float light = LightOf(dyes[0]);
        foreach (Color dye in dyes)
        {
            if (Math.Abs(LightOf(dye) - light) > .3f)
                return dye;
        }
        return light > .55f ? new Color(120, 44, 66) : new Color(255, 236, 190);
    }
}

/// <summary>
/// The moment when a drawing becomes a thing: every trade has its own few seconds of work with the hands. Nothing can go
/// wrong that would not have gone wrong before: whoever does it with care only improves the odds, and whoever is in a hurry
/// can leave it to the workshop.
/// </summary>
internal abstract class HandWork : IDisposable
{
    protected static readonly Color Gold = new(255, 214, 96), Chalk = new(255, 250, 232), Night = new(24, 10, 26);

    private struct Puff
    {
        internal Vector2 At, Way;
        internal float Age, Lasts, Size;
        internal Color Tint;
    }

    /// <summary>One step: how well it came out, from 0 to 1, where on the table and when.</summary>
    internal readonly record struct Step(float How, Vector2 At, float When);

    protected readonly Bench B;
    protected readonly Random Dice = new();
    private readonly List<Step> _marks = new();
    private readonly List<Puff> _puffs = new();
    private readonly List<Texture2D> _baked = new();
    private readonly Dictionary<int, Texture2D> _rings = new();

    protected HandWork(Bench bench) => B = bench;

    /// <summary>The work of a trade, or nothing if it has none.</summary>
    internal static HandWork? For(Bench bench) => bench.Trade.Key switch
    {
        "shirt" => new SewingWork(bench),
        "pants" => new CuttingWork(bench),
        "hat" => new SteamingWork(bench),
        "boots" => new HammerWork(bench),
        "rug" => new WeavingWork(bench),
        "ring" => new CastingWork(bench),
        "treat" => new BakingWork(bench),
        "toy" => new StuffingWork(bench),
        "kite" => new StringWork(bench),
        "glass" => new PanesWork(bench),
        _ => null,
    };

    /// <summary>The steps that are done.</summary>
    internal IReadOnlyList<Step> Marks => _marks;

    /// <summary>How many steps it has.</summary>
    internal abstract int Steps { get; }

    /// <summary>The care taken, from 0 to 1.</summary>
    internal float Care => _marks.Count == 0 ? 0f : _marks.Sum(static step => step.How) / Math.Max(Steps, _marks.Count);

    internal bool IsDone { get; private protected set; }

    /// <summary>What has to be done right now.</summary>
    internal virtual string Words => $"table.work.{B.Trade.Key}";

    /// <summary>Whether a tool takes the place of the pointer.</summary>
    internal virtual bool HidesHand => false;

    /// <summary>Whether there is something under the hand that can be taken.</summary>
    internal virtual bool CanGrab => false;

    /// <summary>Its age in milliseconds.</summary>
    internal float Age { get; private set; }

    /// <summary>The hand, in squares of the art, and whether it is pressing.</summary>
    protected Vector2 Hand { get; private set; }

    protected bool IsPressing { get; private set; }

    /// <summary>With the keys there is no hand to point with: the work finds its own way, a little less well.</summary>
    protected bool ByKeys { get; private set; }

    internal void Update(float past, Vector2 hand, bool isPressing)
    {
        // a slow frame must not make anybody miss
        past = Math.Min(past, 50f);
        Age += past;
        Hand = hand;
        IsPressing = isPressing;
        for (int i = _puffs.Count - 1; i >= 0; i--)
        {
            Puff puff = _puffs[i];
            puff.Age += past;
            if (puff.Age >= puff.Lasts)
            {
                _puffs.RemoveAt(i);
                continue;
            }
            puff.At += puff.Way * (past / 1000f);
            puff.Way *= MathF.Exp(-past * 0.0012f);
            _puffs[i] = puff;
        }
        Live(past);
    }

    protected abstract void Live(float past);

    internal void Press(Vector2 hand, bool byKeys)
    {
        Hand = hand;
        ByKeys = byKeys;
        IsPressing = true;
        Pressed();
    }

    protected virtual void Pressed()
    {
    }

    internal void Release()
    {
        IsPressing = false;
        Released();
    }

    protected virtual void Released()
    {
    }

    internal abstract void Draw(SpriteBatch b, Texture2D art);

    /// <summary>One step is done, this well. Good steps sound higher and higher.</summary>
    protected void Mark(float how, Vector2 at)
    {
        how = Math.Clamp(how, 0f, 1f);
        _marks.Add(new Step(how, at, Age));
        if (how >= 0.85f)
        {
            Say("miniharp_note", 1000 + Scale[Math.Min(_marks.Count, Scale.Length) - 1] * 100, 0.9f);
            B.Burst(at, CloudBit.Star, 6, 14f, null, 620);
        }
        else if (how >= 0.5f)
        {
            Say("miniharp_note", 500 + Scale[Math.Min(_marks.Count, Scale.Length) - 1] * 100, 0.55f);
            B.Burst(at, CloudBit.Sparkle, 5, 11f, null, 520);
        }
    }

    /// <summary>The notes of a job well done: a scale that goes up step by step.</summary>
    private static readonly int[] Scale = { 0, 2, 4, 7, 9, 12, 14, 16 };

    // ------------------------------------------------------------------ sounds
    internal static void Say(string cue, int? pitch = null, float volume = 1f)
    {
        if (Game1.soundBank?.Exists(cue) != true)
            return;
        bool isPlaying = pitch is { } tone ? Game1.playSound(cue, tone, out ICue sound) : Game1.playSound(cue, out sound);
        if (isPlaying && sound != null && volume < 1f)
            sound.Volume = volume;
    }

    /// <summary>A sound that goes on until it is told to stop.</summary>
    internal static ICue? Hum(string cue)
    {
        if (Game1.soundBank?.Exists(cue) != true)
            return null;
        return Game1.playSound(cue, out ICue sound) ? sound : null;
    }

    internal static void Hush(ref ICue? sound)
    {
        if (sound is { IsStopped: false })
            sound.Stop(AudioStopOptions.Immediate);
        sound = null;
    }

    // ------------------------------------------------------------------ steam
    protected void Breathe(Vector2 at, Vector2 way, float lasts, float size = 1f, Color? tint = null)
    {
        if (_puffs.Count < 90)
            _puffs.Add(new Puff { At = at, Way = way, Lasts = lasts, Size = size, Tint = tint ?? Color.White });
    }

    protected void DrawPuffs(SpriteBatch b, Texture2D art)
    {
        foreach (Puff puff in _puffs)
        {
            float t = puff.Age / puff.Lasts;
            Rectangle piece = WorkArt.Steam[Math.Min(3, (int)(t * 4f))];
            Put(b, art, piece, puff.At.X, puff.At.Y, puff.Tint * (0.86f * (1f - t * t)), 0f, new Vector2(9f, 9f), puff.Size * (0.6f + 0.6f * t));
        }
    }

    // ------------------------------------------------------------------ pictures
    /// <summary>A picture made for this work, that goes away with it.</summary>
    protected Texture2D Bake(Color[] pixels, int wide, int tall)
    {
        Texture2D picture = CraftRegistry.ToTexture(pixels, wide, tall);
        _baked.Add(picture);
        return picture;
    }

    /// <summary>
    /// The piece as large as it is worked on: each cell a block, with its corners rounded off, a dark line around it and
    /// the light coming from above. It is two squares wider and taller than its blocks, for the line.
    /// </summary>
    protected Texture2D Enlarge(Rectangle part, int size, bool isUpsideDown = false)
    {
        Color[] cells = B.Cells();
        int wide = part.Width * size + 2, tall = part.Height * size + 2, round = Math.Max(1, size / 3);
        var isIn = new bool[wide * tall];
        var pixels = new Color[wide * tall];
        Color At(int column, int row)
        {
            row = isUpsideDown ? part.Height - 1 - row : row;
            return column < 0 || row < 0 || column >= part.Width || row >= part.Height || !B.IsCloth(part.X + column, part.Y + row) ? Color.Transparent : cells[(part.Y + row) * B.Wide + part.X + column];
        }

        for (int y = 1; y < tall - 1; y++)
        {
            for (int x = 1; x < wide - 1; x++)
            {
                int column = (x - 1) / size, row = (y - 1) / size, dx = (x - 1) % size, dy = (y - 1) % size;
                int sideX = dx * 2 < size ? -1 : 1, sideY = dy * 2 < size ? -1 : 1, near = Math.Min(dx, size - 1 - dx) + Math.Min(dy, size - 1 - dy);
                Color own = At(column, row), across = At(column + sideX, row), along = At(column, row + sideY);
                // a corner that sticks out loses its tip; one that goes in is filled
                if (own.A != 0 ? across.A == 0 && along.A == 0 && near < round : across.A == 0 || along.A == 0 || near >= round)
                    continue;
                isIn[y * wide + x] = true;
                pixels[y * wide + x] = own.A != 0 ? own : along;
            }
        }
        bool In(int x, int y) => x >= 0 && y >= 0 && x < wide && y < tall && isIn[y * wide + x];
        var picture = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                if (!In(x, y))
                {
                    int by = In(x - 1, y) ? y * wide + x - 1 : In(x + 1, y) ? y * wide + x + 1 : In(x, y - 1) ? (y - 1) * wide + x : In(x, y + 1) ? (y + 1) * wide + x : -1;
                    if (by >= 0)
                        picture[y * wide + x] = Color.Lerp(pixels[by], Night, 0.82f);
                    continue;
                }
                float tone = !In(x, y - 1) || !In(x - 1, y) ? 0.26f : !In(x + 1, y) || !In(x, y + 1) ? -0.32f : !In(x + 2, y) || !In(x, y + 2) || !In(x, y + 3) ? -0.17f : ((x + y) & 1) == 0 ? 0.025f : -0.025f;
                picture[y * wide + x] = tone >= 0f ? Color.Lerp(pixels[y * wide + x], Color.White, tone) : Color.Lerp(pixels[y * wide + x], Night, -tone);
            }
        }
        return Bake(picture, wide, tall);
    }

    protected void Put(SpriteBatch b, Texture2D sheet, Rectangle piece, float x, float y, Color? tint = null, float turn = 0f, Vector2? origin = null, float size = 1f, bool flip = false)
        => b.Draw(sheet, B.Spot(x, y), piece, tint ?? Color.White, turn, origin ?? Vector2.Zero, B.Px * size, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 1f);

    /// <summary>A piece with its shadow under it.</summary>
    protected void PutDown(SpriteBatch b, Texture2D sheet, Rectangle piece, float x, float y, float height = 2f, bool flip = false)
    {
        Put(b, sheet, piece, x + height * 0.7f, y + height, Color.Black * 0.32f, flip: flip);
        Put(b, sheet, piece, x, y, flip: flip);
    }

    /// <summary>A tool turned about a point of it, that stays where it is told.</summary>
    /// <param name="asset">The painting the tool is in.</param>
    protected void PutTurned(SpriteBatch b, Rectangle piece, Vector2 at, Vector2 pivot, float turn, float strength = 1f, float shadow = 0f, string asset = WorkArt.Asset)
    {
        int step = WorkArt.StepOf(turn), side = WorkArt.SideOf(piece);
        (float sin, float cos) = MathF.SinCos(step * MathF.Tau / WorkArt.Turns);
        Vector2 arm = pivot - new Vector2(piece.Width / 2f, piece.Height / 2f), corner = at - new Vector2(arm.X * cos - arm.Y * sin, arm.X * sin + arm.Y * cos) - new Vector2(side / 2f);
        Texture2D turned = WorkArt.Of(piece, step, asset);
        if (shadow > 0f)
            b.Draw(turned, B.Spot(corner.X + shadow * 0.7f, corner.Y + shadow), null, Color.Black * (0.32f * strength), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        b.Draw(turned, B.Spot(corner.X, corner.Y), null, Color.White * strength, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
    }

    protected void Fill(SpriteBatch b, float x, float y, float w, float h, Color color) => b.Draw(Game1.staminaRect, B.Box(x, y, w, h), color);

    /// <summary>A line of squares, as if it had been painted.</summary>
    protected void Line(SpriteBatch b, Vector2 from, Vector2 to, Color color, int thick = 1)
    {
        int x0 = (int)MathF.Round(from.X), y0 = (int)MathF.Round(from.Y), x1 = (int)MathF.Round(to.X), y1 = (int)MathF.Round(to.Y);
        int dx = Math.Abs(x1 - x0), dy = Math.Abs(y1 - y0), sx = Math.Sign(x1 - x0), sy = Math.Sign(y1 - y0), all = Math.Max(dx, dy);
        bool isFlat = dx >= dy;
        int startX = x0, startY = y0, length = 0;
        for (int i = 0; i <= all; i++)
        {
            int x = isFlat ? x0 + sx * i : x0 + sx * (int)MathF.Round(dx * i / (float)Math.Max(1, all)), y = isFlat ? y0 + sy * (int)MathF.Round(dy * i / (float)Math.Max(1, all)) : y0 + sy * i;
            if (length > 0 && (isFlat ? y == startY : x == startX))
            {
                length++;
                continue;
            }
            Flush();
            (startX, startY, length) = (x, y, 1);
        }
        Flush();

        void Flush()
        {
            if (length == 0)
                return;
            if (isFlat)
                Fill(b, sx >= 0 ? startX : startX - length + 1, startY, length, thick, color);
            else
                Fill(b, startX, sy >= 0 ? startY : startY - length + 1, thick, length, color);
        }
    }

    /// <summary>A thread that hangs a little between two points.</summary>
    protected void Hang(SpriteBatch b, Vector2 from, Vector2 to, float sag, Color color, int thick = 1)
    {
        const int parts = 12;
        Vector2 before = from;
        for (int i = 1; i <= parts; i++)
        {
            float t = i / (float)parts;
            Vector2 at = Vector2.Lerp(from, to, t) + new Vector2(0f, 4f * sag * t * (1f - t));
            Line(b, before, at, color, thick);
            before = at;
        }
    }

    /// <summary>A thin ring, this many squares from its middle.</summary>
    protected void Ring(SpriteBatch b, Vector2 middle, float radius, Color color)
    {
        int size = Math.Clamp((int)MathF.Round(radius), 2, 40), side = size * 2 + 3;
        if (!_rings.TryGetValue(size, out Texture2D? ring))
        {
            var pixels = new Color[side * side];
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    float away = MathF.Sqrt((x - size - 1) * (x - size - 1) + (y - size - 1) * (y - size - 1));
                    if (MathF.Abs(away - size) < 0.62f)
                        pixels[y * side + x] = Color.White;
                }
            }
            _rings[size] = ring = Bake(pixels, side, side);
        }
        b.Draw(ring, B.Spot(middle.X - size - 1f + 0.5f / B.Px, middle.Y - size), null, Night * (0.5f * color.A / 255f), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        b.Draw(ring, B.Spot(middle.X - size - 1f, middle.Y - size - 1f), null, color, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
    }

    /// <summary>The sign that something is about to be on time: a ring that closes and turns to gold.</summary>
    /// <param name="isBold">Where there is a lot to see behind it: twice as thick, and dark at both sides.</param>
    protected void Closing(SpriteBatch b, Vector2 middle, float away, float perfect, float strength = 1f, bool isBold = false)
    {
        bool isNow = away <= perfect;
        One(6f, (isNow ? Gold : Chalk) * (0.95f * strength));
        if (!isNow)
            One(6f + Math.Min(20f, away), Color.Lerp(Gold, Chalk, Math.Min(1f, away / 18f)) * (strength * Math.Clamp(1.15f - away / 26f, 0f, 1f)));
        else
            One(isBold ? 9f : 8f, Gold * (0.6f * strength));

        void One(float radius, Color color)
        {
            if (isBold)
            {
                Color dark = Night * (0.62f * color.A / 255f);
                Ring(b, middle, radius - 1f, dark);
                Ring(b, middle, radius + 2f, dark);
                Ring(b, middle, radius + 1f, color);
            }
            Ring(b, middle, radius, color);
        }
    }

    protected static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>How far something has gone since a moment, softly, from 0 to 1.</summary>
    protected float Gone(float since, float lasts) => Ease((Age - since) / lasts);

    /// <summary>How well something was hit: all inside the first distance, nothing beyond the second.</summary>
    protected static float Near(float away, float perfect, float far) => 1f - Math.Clamp((Math.Abs(away) - perfect) / (far - perfect), 0f, 1f);

    public virtual void Dispose()
    {
        foreach (Texture2D picture in _baked)
            picture.Dispose();
        _baked.Clear();
        _rings.Clear();
    }
}
