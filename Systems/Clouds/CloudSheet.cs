using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>The five tones a cloud is painted with, and the ink of the words inside it.</summary>
internal readonly record struct CloudInk(Color Line, Color Light, Color Body, Color Shade, Color Deep, Color Text);

/// <summary>
/// One cloud, painted puff by puff on the CPU at the pixel size of the game's own art. It keeps every moment of its life:
/// the puffs inflating from the speaker's mouth, eight breaths that loop while it talks, and the puffs drifting apart when
/// it is done. All of it is painted aside while the game goes on; only what is needed before that is painted on the spot.
/// </summary>
internal sealed class CloudSheet : IDisposable
{
    /// <summary>World pixels per painted pixel, the same as every sprite of the game.</summary>
    internal const int Pixel = 4;

    /// <summary>How far the puffs may stick out of the words, in painted pixels.</summary>
    internal const int Margin = 11;

    internal const int BirthFrames = 7;
    internal const int BreathFrames = 8;
    internal const int FarewellFrames = 8;
    internal const int TailPuffs = 3;

    private const int Frames = BirthFrames + BreathFrames + FarewellFrames;
    private const int Columns = 6;
    private const int TailCell = 11;

    private struct Puff
    {
        public float X, Y, R, Phase;
        public float Delay;     // how late it swells, 0 to 0.5
        public float Hold;      // how long it lasts when the cloud breaks up, 0 to 1
        public bool Filler;
    }

    private readonly List<Puff> _puffs = new();
    private readonly bool[] _painted = new bool[Frames];
    private readonly CloudInk _ink;
    private readonly Texture2D _texture;
    private CloudBrush? _brush;             // only for the moments that could not wait
    private Task<Color[]>? _helper;
    private bool _isWhole, _isBegun;

    /// <summary>Size of the words, in painted pixels.</summary>
    internal int BodyWidth { get; }
    internal int BodyHeight { get; }
    internal int FrameWidth { get; }
    internal int FrameHeight { get; }
    internal Texture2D Texture => _texture;
    internal bool IsGone => _texture.IsDisposed;

    internal CloudSheet(int bodyWidth, int bodyHeight, CloudInk ink, int seed)
    {
        BodyWidth = Math.Max(10, bodyWidth);
        BodyHeight = Math.Max(8, bodyHeight);
        FrameWidth = BodyWidth + Margin * 2;
        FrameHeight = BodyHeight + Margin * 2;
        _ink = ink;

        int rows = (Frames + Columns - 1) / Columns, wide = FrameWidth * Columns, tall = FrameHeight * rows + TailCell;
        _texture = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        Shape(new Random(seed));
        _helper = Task.Run(() => PaintAll(wide, tall));
    }

    /// <summary>Whether every moment of its life is painted: a cloud waits for it before it is born, and no frame of the game has to.</summary>
    internal bool IsReady
    {
        get
        {
            Collect();
            return _isWhole;
        }
    }

    private void Collect()
    {
        if (_helper is not { IsCompleted: true } helper || _texture.IsDisposed)
            return;
        _helper = null;
        if (helper.IsFaulted)
        {
            ModEntry.ModMonitor?.Log($"A cloud could not be painted aside: {helper.Exception?.GetBaseException().Message}", StardewModdingAPI.LogLevel.Trace);
            return;
        }
        Color[] all = helper.Result;
        _texture.SetData(0, new Rectangle(0, 0, _texture.Width, _texture.Height), all, 0, _texture.Width * _texture.Height);
        ArrayPool<Color>.Shared.Return(all);
        Array.Fill(_painted, true);
        _isWhole = _isBegun = true;
    }

    private Color[] PaintAll(int wide, int tall)
    {
        Color[] all = ArrayPool<Color>.Shared.Rent(wide * tall);
        Array.Clear(all, 0, wide * tall);
        var brush = new CloudBrush(FrameWidth, FrameHeight);
        for (int frame = 0; frame < Frames; frame++)
        {
            Fill(brush, frame);
            for (int y = 0; y < FrameHeight; y++)
                Array.Copy(brush.Pixels, y * FrameWidth, all, (frame / Columns * FrameHeight + y) * wide + frame % Columns * FrameWidth, FrameWidth);
        }
        for (int i = 0; i < TailPuffs; i++)
        {
            Color[] cell = TailPicture(i);
            for (int y = 0; y < TailCell; y++)
                Array.Copy(cell, y * TailCell, all, (tall - TailCell + y) * wide + i * TailCell, TailCell);
        }
        return all;
    }

    /// <summary>Somebody needs a moment that is not painted yet.</summary>
    private void Begin()
    {
        if (_isBegun)
            return;
        _isBegun = true;
        _texture.SetData(new Color[_texture.Width * _texture.Height]);
        for (int i = 0; i < TailPuffs; i++)
            _texture.SetData(0, TailCellOf(i), TailPicture(i), 0, TailCell * TailCell);
    }

    public void Dispose() => _texture.Dispose();

    // ------------------------------------------------------------------ what to draw
    internal Rectangle Birth(int frame) => Cell(Math.Clamp(frame, 0, BirthFrames - 1));

    internal Rectangle Breath(int frame) => Cell(BirthFrames + (frame % BreathFrames + BreathFrames) % BreathFrames);

    internal Rectangle Farewell(int frame) => Cell(BirthFrames + BreathFrames + Math.Clamp(frame, 0, FarewellFrames - 1));

    /// <summary>The loose round puffs between the cloud and the mouth: 0 is the largest.</summary>
    internal Rectangle Tail(int size)
    {
        Collect();
        Begin();
        return TailCellOf(Math.Clamp(size, 0, TailPuffs - 1));
    }

    private Rectangle TailCellOf(int size) => new(size * TailCell, _texture.Height - TailCell, TailCell, TailCell);

    private Rectangle Cell(int frame)
    {
        Collect();
        if (!_painted[frame])
        {
            Begin();
            _painted[frame] = true;
            _brush ??= new CloudBrush(FrameWidth, FrameHeight);
            Fill(_brush, frame);
            _texture.SetData(0, new Rectangle(frame % Columns * FrameWidth, frame / Columns * FrameHeight, FrameWidth, FrameHeight), _brush.Pixels, 0, FrameWidth * FrameHeight);
        }
        return new Rectangle(frame % Columns * FrameWidth, frame / Columns * FrameHeight, FrameWidth, FrameHeight);
    }

    // ------------------------------------------------------------------ the shape
    private void Shape(Random dice)
    {
        float w = BodyWidth, h = BodyHeight;
        float R(float from, float to) => from + (float)dice.NextDouble() * (to - from);

        // the crown: taller puffs towards the middle, never two of the same size together
        int crown = Math.Max(2, (int)Math.Round(w / 12.5f));
        for (int i = 0; i < crown; i++)
        {
            float t = (i + 0.5f) / crown;
            float hill = MathF.Sin(MathF.PI * t);
            float r = 6.4f + 2.5f * hill + R(-0.8f, 1.2f) + (i % 2 == 0 ? 0.9f : -0.7f);
            Add(t * w + R(-1.4f, 1.4f), r * 0.44f - hill * 1.0f, r, dice);
        }

        // the sides: one or two round cheeks, not a row of teeth
        int side = Math.Max(1, (int)Math.Round(h / 13f));
        for (int i = 0; i < side; i++)
        {
            float left = Math.Min(h * 0.52f, R(6.0f, 8.4f)), right = Math.Min(h * 0.52f, R(6.0f, 8.4f));
            Add(left * 0.42f, (i + 0.5f + R(-0.12f, 0.12f)) / side * h, left, dice);
            Add(w - right * 0.42f, (i + 0.5f + R(-0.12f, 0.12f)) / side * h, right, dice);
        }

        // the belly: flatter, as the clouds of a drawing are
        int belly = Math.Max(2, (int)Math.Round(w / 14f));
        for (int i = 0; i < belly; i++)
        {
            float t = (i + 0.5f) / belly;
            float r = R(5.0f, 6.8f);
            Add(t * w + R(-2f, 2f), h - r * 0.68f, r, dice);
        }

        // puffs behind the words: they only show while the cloud grows or breaks up
        int row = 0;
        for (float y = 5f; y < h + 1f; y += 7.5f, row++)
        {
            for (float x = row % 2 == 0 ? 5f : 10f; x < w + 1f; x += 10f)
                Add(Math.Clamp(x + R(-2.2f, 2.2f), 4f, w - 4f), Math.Clamp(y + R(-1.6f, 1.6f), 4f, h - 4f), R(7.2f, 9.6f), dice, filler: true);
        }
    }

    private void Add(float x, float y, float r, Random dice, bool filler = false)
    {
        float dx = (x - BodyWidth / 2f) / BodyWidth, dy = (BodyHeight - y) / BodyHeight;
        _puffs.Add(new Puff
        {
            X = x,
            Y = y,
            R = r,
            Phase = (float)dice.NextDouble() * MathF.Tau,
            Delay = Math.Clamp(MathF.Sqrt(dx * dx + dy * dy * 0.5f) * 0.42f + (float)dice.NextDouble() * 0.14f, 0f, 0.5f),
            Hold = (float)dice.NextDouble(),
            Filler = filler
        });
    }

    // ------------------------------------------------------------------ painting
    private void Fill(CloudBrush brush, int frame)
    {
        brush.Clear();
        void Stamp(float x, float y, float r) => brush.Puff(x + Margin, y + Margin, r);
        if (frame < BirthFrames)
        {
            float t = (frame + 1f) / BirthFrames;
            foreach (Puff p in _puffs)
            {
                float k = Math.Clamp((t - p.Delay) / 0.5f, 0f, 1f);
                if (k <= 0f)
                    continue;
                float back = k - 1f, swell = 1f + 2.4f * back * back * back + 1.4f * back * back;
                float travel = 1f - back * back;
                Stamp(MathHelper.Lerp(BodyWidth / 2f, p.X, travel), MathHelper.Lerp(BodyHeight + 3f, p.Y, travel), p.R * swell);
            }
        }
        else if (frame < BirthFrames + BreathFrames)
        {
            float turn = (frame - BirthFrames) / (float)BreathFrames * MathF.Tau;
            foreach (Puff p in _puffs)
            {
                if (!p.Filler)
                    Stamp(p.X + MathF.Cos(turn + p.Phase) * 0.28f, p.Y + MathF.Sin(turn + p.Phase * 1.7f) * 0.28f, p.R + MathF.Sin(turn + p.Phase) * 0.42f);
            }
            brush.Block(Margin + 1, Margin + 1, BodyWidth - 2, BodyHeight - 2);
        }
        else
        {
            float t = (frame - BirthFrames - BreathFrames + 1f) / (FarewellFrames + 1f);
            foreach (Puff p in _puffs)
            {
                // some puffs go at once and some stay to the end: what is left are a few round ones, each on its own way
                float left = Math.Clamp(1f - t / (0.35f + 0.65f * p.Hold), 0f, 1f);
                if (left <= 0f)
                    continue;
                float away = t * t * 0.34f + t * 0.12f;
                float x = p.X + (p.X - BodyWidth / 2f) * away + MathF.Sin(p.Phase + t * 3f) * t * 3f;
                float y = p.Y + (p.Y - BodyHeight / 2f) * away * 0.5f - t * (2f + 4f * p.Hold);
                Stamp(x, y, p.R * MathF.Sqrt(left) * (p.Filler ? 0.92f : 1f));
            }
        }

        brush.Ink(_ink, Margin);
    }

    private Color[] TailPicture(int size)
    {
        var cell = new Color[TailCell * TailCell];
        string[] rows = TailRows[size];
        int left = (TailCell - rows[0].Length) / 2, top = (TailCell - rows.Length) / 2;
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                cell[(top + y) * TailCell + left + x] = rows[y][x] switch
                {
                    'L' => _ink.Line,
                    'w' => _ink.Light,
                    's' => _ink.Shade,
                    'd' => _ink.Deep,
                    '#' => _ink.Body,
                    _ => Color.Transparent
                };
            }
        }
        return cell;
    }

    private static readonly string[][] TailRows =
    {
        new[] { "..LLLL..", ".LwwwwL.", "Lww####L", "Lw#####L", "L####ssL", ".LsssdL.", "..LLLL.." },
        new[] { ".LLLL.", "LwwwwL", "Lw###L", "L##ssL", ".LLLL." },
        new[] { ".LL.", "LwwL", "L#sL", ".LL." }
    };
}
