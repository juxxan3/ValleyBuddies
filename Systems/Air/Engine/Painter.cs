using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>
/// The way from the map to the world that stands, and back: a ring around whoever plays. Inside of it the world stands, outside of it
/// lies the map, and between both goes a drawing in pencil, that is painted again while it stands up with a bounce.
/// </summary>
/// <param name="Radius">Up to where it stands, in tiles.</param>
/// <param name="Paper">Up to where the map has turned into a drawing.</param>
internal readonly record struct Swell(Vector2 Middle, float Radius, float Paper)
{
    /// <summary>In how many tiles the world stands up: a wave gets longer as it goes away.</summary>
    public float Wide => 6f + Radius * 0.2f;

    /// <summary>Where the ring is, the ground is cut at each of these many tiles, and it is flat in between.</summary>
    public const float Fine = 1f;

    public bool Moves => Paper > 0f;

    /// <summary>Whether something this large is being stood up right now, so it is not the same height everywhere.</summary>
    public bool Crosses(float x, float y, float r) => Vector2.Distance(Middle, new Vector2(x, y)) is var far && far - r < Radius && far + r > Radius - Wide;

    /// <summary>How far the ring has gone over a point: 0 before it comes and 1 when it has left.</summary>
    private float PartAt(float x, float y) => Math.Clamp((Radius - Vector2.Distance(Middle, new Vector2(x, y))) / Wide, 0f, 1f);

    private static float Bounce(float part) => part <= 0f ? 0f : part >= 1f ? 1f : 1f - MathF.Exp(-4.4f * part) * MathF.Cos(part * 7f);

    /// <summary>How much of its height keeps the ground there, and how deep the houses are.</summary>
    public float KeepAt(float x, float y) => Bounce(PartAt(x, y));

    /// <summary>How tall what stands there is: it lies down when the ring comes, and stands up again.</summary>
    public float StandAt(float x, float y)
    {
        const float falls = 0.14f;
        float part = PartAt(x, y);
        return part < falls ? 1f - part / falls * 0.94f : 0.06f + 0.94f * Bounce((part - falls) / (1f - falls));
    }
}

/// <summary>Everything that has to be in an image. Whoever prepares it does not touch it again until the painter gives it back.</summary>
internal sealed class Scene
{
    public Lens Lens;
    public Skyline Sky = null!;

    /// <summary>The sky that is coming, and how much of it is here already, from 0 to 256.</summary>
    public Skyline? Next;
    public int Turn;

    /// <summary>Seconds, for the water and the clouds.</summary>
    public float Clock;

    /// <summary>How low the sea of clouds is.</summary>
    public float Sea = -2.4f;

    /// <summary>How much air there is in between: 1 as always, and 0 for a map that is looked at from above.</summary>
    public float Air = 1f;

    /// <summary>
    /// How folded the islands are, like the houses of a book that stand up when it is opened: 0 as always, and with 1 the hills and
    /// the depth of the houses lie down again and what is left is the drawing that the map was at first.
    /// </summary>
    public float Fold;

    /// <summary>At which height everything lies when it is folded: at the feet of whoever is followed, so the valley moves and not them.</summary>
    public float Level;

    /// <summary>Where whoever is followed is: what covers them is seen through. With nothing, there is nobody to lose sight of.</summary>
    public Vector3? Follow;

    /// <summary>The ring in which the world stands, on the way from the map to it. While there is one, <see cref="Fold"/> does not count.</summary>
    public Swell Swell;

    public readonly List<Island> Islands = new();

    /// <summary>Whoever moves on the islands, and the loose clouds, where they are in the sky.</summary>
    public readonly List<Piece> Folk = new(), Clouds = new();

    public readonly List<Dot> Dots = new();
    public readonly List<(Vector3 At, float Radius)> Shadows = new();

    public void Clear()
    {
        Islands.Clear();
        Folk.Clear();
        Clouds.Clear();
        Dots.Clear();
        Shadows.Clear();
    }
}

/// <summary>
/// Paints the sky and its islands from any point, dot by dot and without the graphics card: hills, houses with their walls and
/// their roof, trees and everything that moves.
/// </summary>
internal sealed class Painter
{
    private const int Strip = 12;
    private const float Near = 0.3f;

    /// <summary>With less than this of its height, everything is still its own drawing.</summary>
    private const float Lies = 0.02f;

    /// <summary>What seems to be farther than this is not painted, except the clouds, that reach the horizon.</summary>
    public const float Far = 520f, SeaFar = 1800f;

    /// <summary>How far the sky is said to be.</summary>
    private const float Sky = 1e8f;

    private const byte Plain = 0, Outlined = 1, OwnLight = 2, Wet = 3;

    /// <summary>How far from whoever looks the grass is seen blade by blade, in tiles.</summary>
    private const float Meadow = 15f;

    private static readonly byte[] Checker = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    private static readonly ParallelOptions Hands = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };

    private enum Look : byte { Cut, Cloud, Ground, Wall, Falls }

    /// <summary>A flat face of up to five corners in the image. 1/z, u/z and v/z are planes there.</summary>
    private struct Face
    {
        public uint[][] Art;
        public byte[]? Lamps;
        public int Wide, Tall, Level, Count, Top, Bottom;
        public float Iz, IzX, IzY, U, UX, UY, V, VX, VY, Close;
        public float X0, Y0, X1, Y1, X2, Y2, X3, Y3, X4, Y4;
        public short Tone;
        public Look Look;
        public byte Veil, Lamp;
    }

    public int Wide { get; private set; }
    public int Tall { get; private set; }

    /// <summary>The finished image.</summary>
    public uint[] Sheet { get; private set; } = Array.Empty<uint>();

    private float[] _deep = Array.Empty<float>();       // how far is what there is in each dot
    private byte[] _mark = Array.Empty<byte>();
    private byte[] _lamp = Array.Empty<byte>();
    private byte[] _light = Array.Empty<byte>();        // how light each dot is, to find where a line of pencil goes
    private Face[] _faces = new Face[4096];
    private float[] _keys = new float[4096];
    private int[] _order = new int[4096];
    private int _count;
    private Lens _lens;
    private float _diagonal, _keep = 1f, _level;        // how much of its height keeps what can be folded, and at which one it lies
    private Vector3 _followed;                          // where whoever is followed is
    private float _follow, _slope;                      // how far they are along the ground, if there is anybody, and how much the line to them goes up in each tile
    private Swell _swell;
    private float _stand = 1f;                          // how tall is, for now, the piece that is being added
    private readonly uint[] _cloud = new uint[256];
    private uint _glare;
    private float _clock;
    private int _shade;                                 // how dark the shadow of a cloud that passes is
    private bool _water;                                // whether there is any water in the image
    private readonly Dictionary<uint, Picture> _tufts = new();

    /// <summary>How many faces the last image had.</summary>
    public int Faces => _count;

    public float DeepAt(int x, int y) => (uint)x < (uint)Wide && (uint)y < (uint)Tall ? _deep[y * Wide + x] : 0f;

    private void Fit(int wide, int tall)
    {
        if (Wide == wide && Tall == tall)
            return;
        (Wide, Tall) = (wide, tall);
        Sheet = new uint[wide * tall];
        _deep = new float[wide * tall];
        _mark = new byte[wide * tall];
        _lamp = new byte[wide * tall];
    }

    // ------------------------------------------------------------------ an image
    public void Paint(Scene scene)
    {
        Fit(scene.Lens.Wide, scene.Lens.Tall);
        _lens = scene.Lens;
        _diagonal = MathF.Sqrt(Wide * Wide + Tall * Tall) / 2f;
        _keep = 1f - Math.Clamp(scene.Fold, 0f, 1f);
        _level = scene.Level;
        (_followed, _follow) = (scene.Follow ?? default, 0f);
        if (scene.Follow != null)
        {
            _follow = MathF.Max(0.5f, (_followed.X - _lens.X) * _lens.AheadX + (_followed.Y - _lens.Y) * _lens.AheadY);
            _slope = MathF.Max(0.02f, (_lens.High - _followed.Z) / _follow);
        }
        _swell = scene.Swell;
        if (_swell.Moves && _light.Length != Sheet.Length)
            _light = new byte[Sheet.Length];
        (_count, _clock, _water) = (0, scene.Clock, false);
        SkyLight light = scene.Sky.Light;
        if (scene.Next != null && scene.Turn > 0)
        {
            light = SkyLight.Mix(light, scene.Next.Light, scene.Turn);
            for (int k = 0; k < 256; k++)
                _cloud[k] = Ink.Mix(scene.Sky.Cloud[k], scene.Next.Cloud[k], scene.Turn);
        }
        else
        {
            scene.Sky.Cloud.CopyTo(_cloud, 0);
        }
        light = light with { Thick = light.Thick * scene.Air };
        _glare = Ink.Mix(light.Haze, _cloud[240], 90);
        // at night there is no sun to cover
        _shade = light.Lamps > 0 ? 0 : (int)(34f * scene.Air);

        foreach (Island island in scene.Islands)
        {
            Add(island);
            if (scene.Air > 0.5f)
                AddMeadow(island);
        }
        foreach (Piece piece in scene.Folk)
            Add(piece, 0f, 0f, 0f, 90f);
        foreach (Piece piece in scene.Clouds)
            Add(piece, 0f, 0f, 0f, Far);

        for (int k = 0; k < _count; k++)
        {
            _keys[k] = _faces[k].Close;
            _order[k] = k;
        }
        Array.Sort(_keys, _order, 0, _count);

        int strips = (Tall + Strip - 1) / Strip;
        Parallel.For(0, strips, Hands, strip =>
        {
            int from = strip * Strip, to = Math.Min(Tall, from + Strip);
            Array.Fill(_deep, float.MaxValue, from * Wide, (to - from) * Wide);
            Array.Clear(_mark, from * Wide, (to - from) * Wide);
            Array.Clear(_lamp, from * Wide, (to - from) * Wide);
            for (int k = 0; k < _count; k++)
            {
                ref Face face = ref _faces[_order[k]];
                if (face.Bottom >= from && face.Top < to)
                    Fill(ref face, Math.Max(from, face.Top), Math.Min(to - 1, face.Bottom), scene.Clock);
            }
            for (int y = from; y < to; y++)
            {
                FillSky(scene, y);
                if (_swell.Moves)
                    Weigh(y);
            }
        });
        if (_swell.Moves)
        {
            Parallel.For(0, strips, Hands, strip =>
            {
                for (int y = strip * Strip; y < Math.Min(Tall, (strip + 1) * Strip); y++)
                    Sketch(y);
            });
        }
        foreach ((Vector3 at, float radius) in scene.Shadows)
            Shade(at, radius);
        if (scene.Air > 0.5f)
        {
            foreach (Island island in scene.Islands)
                Smoke(island, scene.Air * 2f - 1f);
        }
        foreach (Dot dot in scene.Dots)
            Plant(dot);
        if (scene.Dots.Count > 0)
        {
            Parallel.For(0, strips, Hands, strip =>
            {
                for (int y = strip * Strip; y < Math.Min(Tall, (strip + 1) * Strip); y++)
                    Mend(y);
            });
        }
        // from high above the water shows its bottom; the lower one looks, the more it is a mirror
        float mirror = scene.Air * MathF.Max(0f, 1f - _lens.SinPitch * 1.5f) * Math.Clamp(1.6f - MathF.Abs(_lens.SinRoll) * 6f, 0f, 1f);
        if (_water && mirror > 0.05f)
        {
            const int band = 32;
            Parallel.For(0, (Wide + band - 1) / band, Hands, part => Mirror(scene, part * band, Math.Min(Wide, (part + 1) * band), (int)(mirror * 150f)));
        }
        Parallel.For(0, strips, Hands, strip =>
        {
            for (int y = strip * Strip; y < Math.Min(Tall, (strip + 1) * Strip); y++)
                Finish(light, y);
        });
    }

    // ------------------------------------------------------------------ what is alive in the valley
    /// <summary>The grass near whoever looks stands up, with the color of the ground where it grows, and the wind goes through it.</summary>
    private void AddMeadow(Island island)
    {
        float ground = island.HighAt(Math.Clamp(_lens.X, island.X, island.X + island.Cols - 0.01f), Math.Clamp(_lens.Y, island.Y, island.Y + island.Rows - 0.01f));
        if (island.Least > 2 || _lens.High - ground > Meadow || island.Ground[2].Length == 0)
            return;
        const int per = Island.T >> 2;
        float cx = _lens.X + _lens.AheadX * Meadow * 0.5f - island.X, cy = _lens.Y + _lens.AheadY * Meadow * 0.5f - island.Y, reach = Meadow * 0.75f;
        uint[] soil = island.Ground[2];
        int wide = island.Cols * per;
        for (int y = Math.Max(0, (int)(cy - reach)); y < Math.Min(island.Rows, cy + reach); y++)
        {
            for (int x = Math.Max(0, (int)(cx - reach)); x < Math.Min(island.Cols, cx + reach); x++)
            {
                if (island.Climb[y * island.Cols + x] != 0)
                    continue;
                for (int k = 0; k < 3; k++)
                {
                    float u = x + Grain.Dice(x * 3 + k, y + 17), v = y + Grain.Dice(x * 3 + k, y + 911);
                    float wx = u + island.X, wy = v + island.Y, away = Vector2.Distance(new Vector2(wx, wy), new Vector2(_lens.X, _lens.Y));
                    if (away > Meadow || _swell.Moves && _swell.KeepAt(wx, wy) < 0.9f)
                        continue;
                    uint c = soil[(int)(v * per) * wide + (int)(u * per)];
                    int r = (int)(c & 255), g = (int)(c >> 8 & 255), b = (int)(c >> 16 & 255);
                    // only where it is really grass, and never on the road
                    if (c >> 24 is Island.Water or Island.Nothing || g < r + 26 || g < b + 26)
                        continue;
                    float half = 0.2f + Grain.Dice(x + k, y * 5) * 0.1f, high = 0.24f + Grain.Dice(x * 7, y + k) * 0.2f, deep = island.HighAt(wx, wy);
                    if (!Sees(wx, wy, deep + 0.2f, 0.5f, out float z) || z < 1.2f)
                        continue;
                    float bend = (MathF.Sin(_clock * 2.1f + wx * 0.55f + wy * 0.3f) + MathF.Sin(_clock * 3.7f + wx * 1.3f) * 0.4f) * 0.07f;
                    Picture art = TuftOf(c, (int)(Grain.Dice(x + k * 31, y) * 3.99f));
                    var side = new Vector3(_lens.SideX * half, _lens.SideY * half, 0f);
                    var feet = new Vector3(wx, wy, deep);
                    var top = new Vector3(bend, bend * 0.4f, high);
                    var face = new Face { Art = art.Art, Wide = art.Wide[0], Tall = art.Tall[0], Look = Look.Cut, Lamp = island.LampAt(wx, wy), Veil = (byte)Math.Clamp((away - Meadow + 4f) * 4f, 0f, 15f) };
                    Quad(ref face, 256, feet - side, new(0f, face.Tall), feet + side, new(face.Wide, face.Tall), feet + side + top, new(face.Wide, 0f), feet - side + top, new(0f, 0f));
                }
            }
        }
    }

    /// <summary>Some blades of grass of a color. There are only a few colors: each one is drawn once.</summary>
    private Picture TuftOf(uint c, int kind)
    {
        c = c & 0xf0f0f0u | 0x080808u;
        uint key = c | (uint)kind << 24;
        if (_tufts.TryGetValue(key, out Picture? known))
            return known;
        if (_tufts.Count > 400)
            _tufts.Clear();
        const int wide = 9, tall = 8;
        var art = new uint[wide * tall];
        for (int blade = 0; blade < 4; blade++)
        {
            float x = 1.2f + blade * 2f + Grain.Dice(blade, kind), lean = (Grain.Dice(blade + 9, kind) - 0.5f) * 3.4f;
            int high = 4 + (int)(Grain.Dice(blade + 5, kind + 3) * 4.5f);
            for (int j = 0; j < high && j < tall; j++)
            {
                int at = (int)(x + lean * j * j / (tall * tall));
                if ((uint)at < wide)
                    art[(tall - 1 - j) * wide + at] = j >= high - 2 ? Ink.Lighten(c | Ink.Solid, 30) : j < 2 ? Ink.Shade(c, 214) : c | Ink.Solid;
            }
        }
        return _tufts[key] = new Picture(art, wide, tall);
    }

    /// <summary>Somebody has lit the fire: small clouds go up from the chimney, grow and come apart with the wind.</summary>
    private void Smoke(Island island, float much)
    {
        const int puffs = 7;
        foreach ((Vector3 front, Vector3 back) in island.Smokes)
        {
            Vector3 top = _lens.Y - island.Y < (front.Y + back.Y) / 2f ? back : front;
            float x = top.X + island.X, y = top.Y + island.Y, high = top.Z + island.Lift;
            if (!Sees(x, y, high + 2f, 4f, out float z) || z > 90f)
                continue;
            for (int k = 0; k < puffs; k++)
            {
                float age = (_clock * 0.16f + k / (float)puffs + Grain.Dice((int)front.X, (int)front.Y)) % 1f, size = (0.22f + age * 0.55f) * MathF.Min(1f, (1f - age) * 3f) * much;
                if (_lens.See(x + age * age * 2.2f + MathF.Sin(_clock + k * 2f) * 0.12f, y - age * 0.4f, high + age * 3.4f, out float u, out float v, out float far) && far > 2.5f)
                {
                    Vector2 at = _lens.Tilt(u, v);
                    Puff(new Dot(at.X, at.Y, far, size * 2f * _lens.Focal / far, 232, false, true));
                }
            }
        }
    }

    /// <summary>
    /// The water gives back what stands beyond it, and the sky, upside down and trembling. The ground of its bank lies as low as the
    /// water, so it is not seen there: what stands further back begins already higher, the more the further it is.
    /// </summary>
    private void Mirror(Scene scene, int left, int right, int most)
    {
        Span<int> froms = stackalloc int[right - left];
        Span<float> banks = stackalloc float[right - left];
        froms.Fill(-1);
        float size = _lens.Focal * _lens.Stretch, half = Tall / 2f - 0.5f, sin = _lens.SinPitch, cos = _lens.CosPitch;
        for (int y = 1; y < Tall; y++)
        {
            int row = y * Wide, shake = (int)(MathF.Sin(y * 0.8f + _clock * 3.2f) * 1.6f);
            // how much the line that goes through this row goes down, how much of the light comes back at that angle, and how far over the horizon it does
            float slope = (y - half) / size, down = sin + slope * cos, over = (y - half) / _lens.Stretch + sin / cos * _lens.Focal;
            int back = (int)(most * Math.Clamp(1.25f - 1.6f * down, 0.3f, 1.15f));
            for (int x = left; x < right; x++)
            {
                int at = row + x, k = x - left;
                if (_mark[at] != Wet)
                    continue;
                // what is nearer than the water, like a tree on this bank, is not reflected in it
                if (_mark[at - Wide] != Wet && _deep[at - Wide] > _deep[at] * 0.96f)
                    (froms[k], banks[k]) = (y - 1, _deep[at] * 0.96f);
                int from = froms[k];
                if (from < 0)
                    continue;
                // up from the bank, until something that falls here when it is turned upside down
                float level = -_deep[at] * down;
                bool found = false;
                for (; from > 0; from--)
                {
                    int there = from * Wide + x;
                    float z = _deep[there];
                    if (_mark[there] == Wet || z <= banks[k])
                        continue;
                    float tilt = (from - half) / size, ahead = z * (cos - tilt * sin), up = 2f * level + z * (sin + tilt * cos), falls = (-ahead * sin - up * cos) / (ahead * cos - up * sin) * size + half;
                    if (falls < y - 0.5f)
                        continue;
                    // what falls further down has air under it, like the top of a tree: the sky is seen through there
                    found = z < Sky && falls < y + 2.5f;
                    break;
                }
                froms[k] = from;
                int aside = Math.Clamp(x + shake, 0, Wide - 1), seen = from * Wide + aside;
                Sheet[at] = Ink.Mix(Sheet[at], !found ? AirAt(scene, aside + 0.5f - Wide / 2f, -over) : _mark[seen] != Wet && _deep[seen] > banks[k] ? Sheet[seen] : Sheet[seen - aside + x], back);
            }
        }
    }

    // ------------------------------------------------------------------ what can be seen
    /// <summary>Whether a ball touches what is looked at, and how far its middle is.</summary>
    private bool Sees(float x, float y, float high, float r, out float z)
    {
        float dx = x - _lens.X, dy = y - _lens.Y, up = high - _lens.High;
        float ahead = dx * _lens.AheadX + dy * _lens.AheadY, side = dx * _lens.SideX + dy * _lens.SideY;
        z = ahead * _lens.CosPitch - up * _lens.SinPitch;
        if (z < -r || z > Far * _lens.Nearer + r)
            return false;
        if (z < r + 1f)
            return true;
        float down = -ahead * _lens.SinPitch - up * _lens.CosPitch, reach = _diagonal * z / _lens.Focal + r * 1.25f;
        return side * side + down * down < reach * reach;
    }

    private void Add(Island island)
    {
        float half = MathF.Sqrt(island.Cols * island.Cols + island.Rows * island.Rows) / 2f;
        if (!Sees(island.X + island.Cols / 2f, island.Y + island.Rows / 2f, island.Lift, half, out _))
            return;
        var corner = new Vector3(island.X, island.Y, island.Lift);
        foreach (ref readonly Slab slab in island.Slabs.AsSpan())
        {
            float mx = slab.Middle.X + island.X, my = slab.Middle.Y + island.Y;
            if (Sees(mx, my, Folded(slab.Middle.Z, mx, my) + island.Lift, slab.Radius, out float z))
                Add(island, slab, corner, z);
        }
        foreach (Island.Cell cell in island.Cells)
        {
            float mx = cell.Middle.X + island.X, my = cell.Middle.Y + island.Y;
            if (!Sees(mx, my, Folded(cell.Middle.Z, mx, my) + island.Lift, cell.Radius, out float z))
                continue;
            foreach (Piece piece in cell.Pieces)
            {
                if (!piece.IsGone)
                    Add(piece, island.X, island.Y, island.Lift, 300f);
            }
        }
    }

    /// <summary>How high something of the ground is when it keeps only a part of its height. The rock under the island is never folded: it goes with its edge.</summary>
    /// <param name="level">At which height everything lies in the end.</param>
    public static float Lay(float high, float level, float keep) => (high > 0f ? high * keep : high) + level * (1f - keep);

    private float Folded(float high, float x, float y) => Lay(high, _level, KeepAt(x, y));

    private float KeepAt(float x, float y) => _swell.Moves ? _swell.KeepAt(x, y) : _keep;

    /// <summary>Where a corner of the ground is now.</summary>
    private Vector3 Put(Vector3 at, Vector3 corner)
    {
        float x = at.X + corner.X, y = at.Y + corner.Y, high = Folded(at.Z, x, y) + corner.Z;
        return new Vector3(x, y, _swell.Moves && at.Z > 0f ? Duck(x, y, high) : high);
    }

    /// <summary>While whoever looks goes up or down, a hill that would cover whoever is followed ducks until they are seen over it.</summary>
    private float Duck(float x, float y, float high)
    {
        if (_follow <= 0f)
            return high;
        float dx = x - _lens.X, dy = y - _lens.Y, before = _follow - (dx * _lens.AheadX + dy * _lens.AheadY);
        if (before <= 0f)
            return high;
        float most = _followed.Z - 0.4f + MathF.Max(0f, before * _slope - 0.3f);
        return high <= most ? high : MathHelper.Lerp(most, high, Grain.Smooth(3.5f, 9f, MathF.Abs(dx * _lens.SideX + dy * _lens.SideY)));
    }

    /// <summary>Whether something this large is where the hills duck.</summary>
    private bool Ducks(float x, float y, float r)
    {
        const float highest = 16f;
        float dx = x - _lens.X, dy = y - _lens.Y, before = _follow - (dx * _lens.AheadX + dy * _lens.AheadY);
        return _follow > 0f && before > -r && before < highest / _slope + r && MathF.Abs(dx * _lens.SideX + dy * _lens.SideY) < 9f + r;
    }

    /// <summary>What the ring is crossing is cut until each part is small: it bends with the ring, and no crack opens in the hills.</summary>
    private void Bend(ref Face face, Vector3 corner, Vector3 a, Vector2 ta, Vector3 b, Vector2 tb, Vector3 c, Vector2 tc, Vector3 d, Vector2 td)
    {
        float mx = (a.X + c.X) / 2f + corner.X, my = (a.Y + c.Y) / 2f + corner.Y, r = Vector3.Distance(a, c) / 2f;
        if (_swell.Crosses(mx, my, r) || Ducks(mx, my, r))
        {
            float s = CutBetween(a, b);
            if (s > 0f)
            {
                (Vector3 up, Vector3 low) = (Vector3.Lerp(a, b, s), Vector3.Lerp(d, c, s));
                (Vector2 tup, Vector2 tlow) = (Vector2.Lerp(ta, tb, s), Vector2.Lerp(td, tc, s));
                Bend(ref face, corner, a, ta, up, tup, low, tlow, d, td);
                Bend(ref face, corner, up, tup, b, tb, c, tc, low, tlow);
                return;
            }
            s = CutBetween(a, d);
            if (s > 0f)
            {
                (Vector3 left, Vector3 right) = (Vector3.Lerp(a, d, s), Vector3.Lerp(b, c, s));
                (Vector2 tleft, Vector2 tright) = (Vector2.Lerp(ta, td, s), Vector2.Lerp(tb, tc, s));
                Bend(ref face, corner, a, ta, b, tb, right, tright, left, tleft);
                Bend(ref face, corner, left, tleft, right, tright, c, tc, d, td);
                return;
            }
        }
        Span<Vector3> v = stackalloc Vector3[] { Put(a, corner), Put(b, corner), Put(c, corner), Put(d, corner) };
        Span<Vector2> t = stackalloc Vector2[] { ta, tb, tc, td };
        Add(ref face, v, t);
    }

    /// <summary>In which part of the way between two corners to cut, or 0. It is always at the same lines of the map, so what touches is cut at the same points.</summary>
    private static float CutBetween(Vector3 a, Vector3 b)
    {
        (float from, float to) = MathF.Abs(b.X - a.X) >= MathF.Abs(b.Y - a.Y) ? (a.X, b.X) : (a.Y, b.Y);
        if (MathF.Abs(to - from) <= Swell.Fine)
            return 0f;
        float part = (MathF.Round((from + to) / 2f / Swell.Fine) * Swell.Fine - from) / (to - from);
        return part is > 0.001f and < 0.999f ? part : 0f;
    }

    private void Add(Island island, in Slab slab, Vector3 corner, float z)
    {
        Span<Vector2> t = stackalloc Vector2[] { slab.Ta, slab.Tb, slab.Tc, slab.Td };
        var face = new Face { Tone = slab.Tone };
        if (slab.Type == Slab.Kind.Ground)
        {
            face.Look = Look.Ground;
            face.Art = island.Ground;
            face.Level = island.Least;
            face.Wide = island.Cols * Island.T;
            face.Tall = island.Rows * Island.T;
            face.Lamps = island.Lamps;
        }
        else if (slab.Type == Slab.Kind.Falls)
        {
            Picture falls = CloudStuff.Falls;
            face.Look = Look.Falls;
            face.Art = falls.Art;
            (face.Wide, face.Tall) = (falls.Wide[0], falls.Tall[0]);
        }
        else if ((slab.Type == Slab.Kind.Wall ? slab.Art ?? island.Rock : slab.Art) is { } art)
        {
            int n = LevelAt(z);
            face.Look = slab.Type == Slab.Kind.Wall ? Look.Wall : Look.Cut;
            face.Art = art.Art;
            face.Level = n;
            (face.Wide, face.Tall) = (art.Wide[n], art.Tall[n]);
            float part = 1f / (1 << n);
            for (int k = 0; k < 4; k++)
                t[k] *= part;
        }
        else
        {
            return;
        }
        if (_swell.Moves && (_level > 0f || MathF.Max(slab.A.Z, slab.B.Z) > 0f))
        {
            Bend(ref face, corner, slab.A, t[0], slab.B, t[1], slab.C, t[2], slab.D, t[3]);
            return;
        }
        Span<Vector3> v = stackalloc Vector3[] { Put(slab.A, corner), Put(slab.B, corner), Put(slab.C, corner), Put(slab.D, corner) };
        Add(ref face, v, t);
    }

    private int LevelAt(float z)
    {
        float texel = Island.T * z / _lens.Focal;
        return texel < 1.4f ? 0 : texel < 2.8f ? 1 : texel < 5.6f ? 2 : 3;
    }

    // ------------------------------------------------------------------ what stands
    private void Add(Piece p, float ox, float oy, float lift, float limit)
    {
        // a loose cloud is not on the ground, and it stays where it is
        float x = p.X + ox, foot = p.Foot + oy, keep = p.Shape == Shape.Cloud ? 1f : KeepAt(x, foot), ground = p.Base + (_level - p.Hill) * (1f - keep) + lift, r = MathF.Max(p.Half + p.Deep, p.High * 0.5f);
        bool lies = keep < Lies;
        if (p.Only != Only.Both && lies != (p.Only == Only.Map))
            return;
        _stand = 1f;
        if (_swell.Moves && p.Shape != Shape.Cloud)
        {
            _stand = _swell.StandAt(x, foot);
            if (p.Hill > 0f)
                ground = Duck(x, foot, ground);
        }
        if (!Sees(x, foot - p.Deep * 0.5f, ground + p.High * 0.5f, r, out float z) || z > limit * _lens.Nearer)
            return;
        if (z > 1f && p.High * _lens.Focal / z < 1.5f)
            return;
        if (p.Shape != Shape.House && z < 1.1f)
            return;

        // clouds are drawn bigger than they are painted
        float texels = p.Shape == Shape.Cloud ? p.Art.Wide[0] / (p.Half * 2f) : Island.T;
        float texel = texels * MathF.Max(z, 0.5f) / _lens.Focal;
        int n = texel < 1.4f ? 0 : texel < 2.8f ? 1 : texel < 5.6f ? 2 : 3;
        float uw = p.Art.Wide[n], vh = p.Art.Tall[n];
        (float ua, float ub) = p.Flip ? (uw, 0f) : (0f, uw);
        int veil = p.Veil;
        float seem = z / _lens.Nearer;
        if (seem < 5f && p.Shape != Shape.House)
            veil = Math.Max(veil, (int)((5f - seem) * 4.6f));
        else if (p.Shape == Shape.Cloud && seem < 26f)
            veil = Math.Max(veil, (int)((26f - seem) * 0.6f));
        // whoever is followed is not lost behind a bush; nor behind a house, when one looks from above and cannot go around it
        if (_follow > 0f && p.Shape != Shape.Cloud && (p.Shape != Shape.House || _swell.Moves || _keep < 1f))
            veil = Math.Max(veil, VeilOver(p, x, foot, ground, p.Deep * keep));
        if (veil >= 16)
            return;
        var face = new Face { Art = p.Art.Art, Level = n, Wide = p.Art.Wide[n], Tall = p.Art.Tall[n], Tone = 256, Lamp = p.Lamp, Veil = (byte)veil, Look = p.Shape == Shape.Cloud ? Look.Cloud : Look.Cut };
        float x0 = x - p.Half, x1 = x + p.Half, high = p.High * _stand;
        switch (p.Shape)
        {
            case Shape.Stand:
            case Shape.Cloud:
            {
                var side = new Vector3(_lens.SideX * p.Half, _lens.SideY * p.Half, 0f);
                var feet = new Vector3(x, foot - (p.Shape == Shape.Stand ? 0.18f : 0f), ground);
                var up = new Vector3(0f, 0f, high);
                if (p.Sway && !lies)
                {
                    // the wind comes in waves: the trees of a wood do not all move at once
                    float bend = (MathF.Sin(_clock * 1.25f + x * 0.35f + foot * 0.2f) + MathF.Sin(_clock * 2.3f + x) * 0.3f) * p.High * 0.02f * keep;
                    (up.X, up.Y) = (_lens.SideX * bend, _lens.SideY * bend);
                }
                Quad(ref face, 256, feet - side, new(ua, vh), feet + side, new(ub, vh), feet + side + up, new(ub, 0f), feet - side + up, new(ua, 0f));
                break;
            }
            case Shape.Side when !lies && p.Roof is { } side:
            {
                (face.Art, face.Wide, face.Tall) = (side.Art, side.Wide[n], side.Tall[n]);
                float back = foot - p.Deep, top = ground + side.Tall[0] / (float)Island.T * _stand;
                Quad(ref face, _lens.X > x ? 236 : 206, new(x, foot, ground), new(0f, face.Tall), new(x, back, ground), new(face.Wide, face.Tall), new(x, back, top), new(face.Wide, 0f), new(x, foot, top), new(0f, 0f));
                break;
            }
            case Shape.Fence:
            case Shape.Side:
                Quad(ref face, _lens.Y > foot ? 256 : 214, new(x0, foot, ground), new(ua, vh), new(x1, foot, ground), new(ub, vh), new(x1, foot, ground + high), new(ub, 0f), new(x0, foot, ground + high), new(ua, 0f));
                break;
            default:
            {
                float deep = p.Deep * keep;
                if (!lies && p.Body is { } body)
                    face.Art = body.Art;
                if (lies || deep < 0.05f)
                    Quad(ref face, 256, new(x0, foot, ground), new(ua, vh), new(x1, foot, ground), new(ub, vh), new(x1, foot, ground + high), new(ub, 0f), new(x0, foot, ground + high), new(ua, 0f));
                else if (p.Outline != null)
                    AddPointed(ref face, p, p.Outline, x0, x1, foot, ground, deep, n);
                else
                    AddHouse(ref face, p, x0, x1, foot, ground, deep, n);
                break;
            }
        }
    }

    /// <summary>How much is seen through something because it is right before whoever is followed, from 0 to 14.</summary>
    private int VeilOver(Piece p, float x, float foot, float ground, float deep)
    {
        float dx = x - _lens.X, dy = foot - deep / 2f - _lens.Y, side = MathF.Abs(dx * _lens.SideX + dy * _lens.SideY);
        // what faces whoever looks has only its width; a house has corners
        bool faces = p.Shape == Shape.Stand;
        float wide = faces ? p.Half : p.Half * MathF.Abs(_lens.SideX) + deep / 2f * MathF.Abs(_lens.SideY), along = faces ? 0f : p.Half * MathF.Abs(_lens.AheadX) + deep / 2f * MathF.Abs(_lens.AheadY);
        float before = _follow - (dx * _lens.AheadX + dy * _lens.AheadY);
        // tall grass and weeds cover a whole kart: they are seen through a little more, and further to the sides
        bool isLow = faces && p.High < 1.8f;
        if (side > wide + (isLow ? 1.15f : 0.9f) || before + along <= 0.1f)
            return 0;
        // the line from whoever looks to whoever is followed goes through it if it passes over its foot and under its top
        float low = (before + along) * _slope - (ground - _followed.Z), top = ground + p.High - _followed.Z - (before - along) * _slope;
        return low <= 0f || top <= 0f ? 0 : (int)MathF.Min(MathF.Min((before + along) * 18f, MathF.Min(low * 40f, top * (isLow ? 26f : 9f))), isLow ? 14f : 11f);
    }

    /// <summary>A house with its walls up to the eaves and a roof of two slopes. The drawing of the roof is used in front and, turned around, behind.</summary>
    private void AddHouse(ref Face face, Piece p, float x0, float x1, float y, float ground, float deep, int n)
    {
        float uw = face.Wide, vh = face.Tall, eave = MathF.Min(p.Eave, p.High - 0.5f), top = MathF.Max(eave + 0.3f, p.High - deep * 0.5f) * _stand;
        float middle = y - deep * 0.5f, back = y - deep, cut = vh * (1f - eave / p.High);
        float low = ground, wall = ground + eave * _stand, peak = ground + top;
        Quad(ref face, 256, new(x0, middle, peak), new(0f, 0f), new(x1, middle, peak), new(uw, 0f), new(x1, y, wall), new(uw, cut), new(x0, y, wall), new(0f, cut));
        Quad(ref face, 200, new(x1, middle, peak), new(0f, 0f), new(x0, middle, peak), new(uw, 0f), new(x0, back, wall), new(uw, cut), new(x1, back, wall), new(0f, cut));
        if (_lens.Y > y)
            Quad(ref face, 256, new(x0, y, low), new(0f, vh), new(x1, y, low), new(uw, vh), new(x1, y, wall), new(uw, cut), new(x0, y, wall), new(0f, cut));
        if (_lens.Y < back)
            Quad(ref face, 190, new(x1, back, low), new(0f, vh), new(x0, back, low), new(uw, vh), new(x0, back, wall), new(uw, cut), new(x1, back, wall), new(0f, cut));
        if (_lens.X < x0 && p.West is { } west)
            Side(ref face, west, 176, x0, west.Wide[n], 0f);
        if (_lens.X > x1 && p.East is { } east)
            Side(ref face, east, 220, x1, 0f, east.Wide[n]);

        // the triangle above the walls of the sides repeats what is under the eaves
        void Side(ref Face face, Picture art, int tone, float x, float ua, float ub)
        {
            (face.Art, face.Wide, face.Tall) = (art.Art, art.Wide[n], art.Tall[n]);
            float tall = face.Tall, gable = tall * 0.35f;
            Quad(ref face, tone, new(x, y, low), new(ua, tall), new(x, back, low), new(ub, tall), new(x, back, wall), new(ub, 0f), new(x, y, wall), new(ua, 0f));
            Span<Vector3> v = stackalloc Vector3[] { new(x, y, wall), new(x, back, wall), new(x, middle, peak) };
            Span<Vector2> t = stackalloc Vector2[] { new(ua, gable), new(ub, gable), new((ua + ub) * 0.5f, 0f) };
            face.Tone = (short)(tone - 14);
            Add(ref face, v, t);
        }
    }

    /// <summary>A roof that ends in a point towards the south: the whole front stands and behind it goes a roof that follows its outline.</summary>
    private void AddPointed(ref Face face, Piece p, float[] outline, float x0, float x1, float y, float ground, float deep, int n)
    {
        float uw = face.Wide, vh = face.Tall, back = y - deep, step = 8f / Island.T, s = 1 << n, dots = Island.T / s, high = p.High * _stand;
        if (_lens.Y > y)
            Quad(ref face, 256, new(x0, y, ground), new(0f, vh), new(x1, y, ground), new(uw, vh), new(x1, y, ground + high), new(uw, 0f), new(x0, y, ground + high), new(0f, 0f));
        if (_lens.Y < back)
            Quad(ref face, 190, new(x1, back, ground), new(0f, vh), new(x0, back, ground), new(uw, vh), new(x0, back, ground + high), new(uw, 0f), new(x1, back, ground + high), new(0f, 0f));
        if (p.Roof is { } roof)
        {
            // its tiles, again and again until the back
            Face tiles = face;
            (tiles.Look, tiles.Art, tiles.Wide, tiles.Tall) = (Look.Wall, roof.Art, roof.Wide[n], roof.Tall[n]);
            float end = deep * dots;
            for (int k = 0; k + 1 < outline.Length; k++)
            {
                float a = outline[k], b = outline[k + 1], left = x0 + k * step, right = MathF.Min(x1, x0 + (k + 1) * step), u0 = k * 8f / s, u1 = (k + 1) * 8f / s;
                if (a >= 0.5f && b >= 0.5f)
                    Quad(ref tiles, b > a ? 212 : b < a ? 236 : 250, new(left, back, ground + a * _stand), new(u0, end), new(right, back, ground + b * _stand), new(u1, end), new(right, y, ground + b * _stand), new(u1, 0f), new(left, y, ground + a * _stand), new(u0, 0f));
            }
        }
        int first = 0, last = outline.Length - 1;
        while (first < last && outline[first] < 0.5f)
            first++;
        while (last > 0 && outline[last] < 0.5f)
            last--;
        float xw = x0 + first * step, xe = MathF.Min(x1, x0 + last * step), hw = ground + outline[first] * _stand, he = ground + outline[last] * _stand;
        if (_lens.X < xw && p.West is { } west)
        {
            (face.Art, face.Wide, face.Tall) = (west.Art, west.Wide[n], west.Tall[n]);
            Quad(ref face, 176, new(xw, back, ground), new(0f, face.Tall), new(xw, y, ground), new(face.Wide, face.Tall), new(xw, y, hw), new(face.Wide, 0f), new(xw, back, hw), new(0f, 0f));
        }
        if (_lens.X > xe && p.East is { } east)
        {
            (face.Art, face.Wide, face.Tall) = (east.Art, east.Wide[n], east.Tall[n]);
            Quad(ref face, 220, new(xe, y, ground), new(0f, face.Tall), new(xe, back, ground), new(face.Wide, face.Tall), new(xe, back, he), new(face.Wide, 0f), new(xe, y, he), new(0f, 0f));
        }
    }

    private void Quad(ref Face face, int tone, Vector3 a, Vector2 ta, Vector3 b, Vector2 tb, Vector3 c, Vector2 tc, Vector3 d, Vector2 td)
    {
        Span<Vector3> v = stackalloc Vector3[] { a, b, c, d };
        Span<Vector2> t = stackalloc Vector2[] { ta, tb, tc, td };
        face.Tone = (short)tone;
        Add(ref face, v, t);
    }

    // ------------------------------------------------------------------ from the sky to the image
    /// <summary>Puts a face of three or four corners in the image: what is behind whoever looks is cut away.</summary>
    private void Add(ref Face face, Span<Vector3> corners, Span<Vector2> marks)
    {
        int n = corners.Length;
        bool whole = true;
        for (int k = 0; k < n; k++)
        {
            float dx = corners[k].X - _lens.X, dy = corners[k].Y - _lens.Y, up = corners[k].Z - _lens.High;
            float ahead = dx * _lens.AheadX + dy * _lens.AheadY;
            corners[k] = new Vector3(dx * _lens.SideX + dy * _lens.SideY, -ahead * _lens.SinPitch - up * _lens.CosPitch, ahead * _lens.CosPitch - up * _lens.SinPitch);
            whole &= corners[k].Z >= Near;
        }
        Span<Vector3> v = stackalloc Vector3[6];
        Span<Vector2> t = stackalloc Vector2[6];
        int m = 0;
        for (int k = 0; k < n; k++)
        {
            Vector3 p = corners[k];
            if (whole || p.Z >= Near)
            {
                v[m] = p;
                t[m++] = marks[k];
            }
            if (whole)
                continue;
            Vector3 q = corners[(k + 1) % n];
            if (p.Z >= Near == q.Z >= Near)
                continue;
            float part = (Near - p.Z) / (q.Z - p.Z);
            v[m] = Vector3.Lerp(p, q, part);
            t[m++] = Vector2.Lerp(marks[k], marks[(k + 1) % n], part);
        }
        if (m < 3)
            return;
        m = Math.Min(m, 5);

        Span<float> x = stackalloc float[5], y = stackalloc float[5];
        float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, close = float.MaxValue;
        for (int k = 0; k < m; k++)
        {
            float zoom = _lens.Focal / v[k].Z, u = v[k].X * zoom, w = v[k].Y * zoom * _lens.Stretch;
            x[k] = Wide / 2f + u * _lens.CosRoll - w * _lens.SinRoll;
            y[k] = Tall / 2f + u * _lens.SinRoll + w * _lens.CosRoll;
            x0 = MathF.Min(x0, x[k]);
            x1 = MathF.Max(x1, x[k]);
            y0 = MathF.Min(y0, y[k]);
            y1 = MathF.Max(y1, y[k]);
            close = MathF.Min(close, v[k].Z);
        }
        if (x1 < 0f || y1 < 0f || x0 >= Wide || y0 >= Tall || y1 - y0 < 0.4f)
            return;

        // the three corners that open the widest triangle say where the drawing goes
        int p1 = 1, p2 = 2;
        double most = 0.0;
        for (int i = 1; i < m - 1; i++)
        {
            for (int j = i + 1; j < m; j++)
            {
                double size = Math.Abs(((double)x[i] - x[0]) * ((double)y[j] - y[0]) - ((double)x[j] - x[0]) * ((double)y[i] - y[0]));
                if (size > most)
                    (most, p1, p2) = (size, i, j);
            }
        }
        if (most < 0.4)
            return;
        double ax = x[p1] - x[0], ay = y[p1] - y[0], bx = x[p2] - x[0], by = y[p2] - y[0], turn = 1.0 / (ax * by - bx * ay);
        double i0 = 1.0 / v[0].Z, i1 = 1.0 / v[p1].Z, i2 = 1.0 / v[p2].Z, cx = x[0], cy = y[0];
        void Plane(double f0, double f1, double f2, out float at, out float byX, out float byY)
        {
            double a = f1 - f0, b = f2 - f0, px = (a * by - b * ay) * turn, py = (b * ax - a * bx) * turn;
            (byX, byY, at) = ((float)px, (float)py, (float)(f0 - px * cx - py * cy));
        }
        Plane(i0, i1, i2, out face.Iz, out face.IzX, out face.IzY);
        Plane(t[0].X * i0, t[p1].X * i1, t[p2].X * i2, out face.U, out face.UX, out face.UY);
        Plane(t[0].Y * i0, t[p1].Y * i1, t[p2].Y * i2, out face.V, out face.VX, out face.VY);
        (face.X0, face.Y0, face.X1, face.Y1, face.X2, face.Y2) = (x[0], y[0], x[1], y[1], x[2], y[2]);
        (face.X3, face.Y3) = m > 3 ? (x[3], y[3]) : (0f, 0f);
        (face.X4, face.Y4) = m > 4 ? (x[4], y[4]) : (0f, 0f);
        face.Count = m;
        face.Top = Math.Max(0, (int)MathF.Floor(y0));
        face.Bottom = Math.Min(Tall - 1, (int)MathF.Ceiling(y1));
        face.Close = close;
        if (_count == _faces.Length)
        {
            Array.Resize(ref _faces, _count * 2);
            Array.Resize(ref _keys, _count * 2);
            Array.Resize(ref _order, _count * 2);
        }
        _faces[_count++] = face;
    }

    // ------------------------------------------------------------------ dot by dot
    private void Fill(ref Face f, int top, int bottom, float clock)
    {
        Span<float> xs = stackalloc float[] { f.X0, f.X1, f.X2, f.X3, f.X4 }, ys = stackalloc float[] { f.Y0, f.Y1, f.Y2, f.Y3, f.Y4 };
        for (int y = top; y <= bottom; y++)
        {
            float py = y + 0.5f, x0 = float.MaxValue, x1 = float.MinValue;
            for (int i = 0; i < f.Count; i++)
            {
                int j = i + 1 == f.Count ? 0 : i + 1;
                float ya = ys[i], yb = ys[j];
                if (ya <= py == yb <= py)
                    continue;
                float x = xs[i] + (py - ya) / (yb - ya) * (xs[j] - xs[i]);
                x0 = MathF.Min(x0, x);
                x1 = MathF.Max(x1, x);
            }
            if (x0 > x1)
                continue;
            int from = Math.Max(0, (int)MathF.Ceiling(x0 - 0.5f)), to = Math.Min(Wide - 1, (int)MathF.Ceiling(x1 - 0.5f) - 1);
            if (from > to)
                continue;
            switch (f.Look)
            {
                case Look.Ground:
                    Ground(ref f, y, from, to, clock);
                    break;
                case Look.Wall:
                    Wall(ref f, y, from, to, 0);
                    break;
                case Look.Falls:
                    Wall(ref f, y, from, to, (int)(clock * 46f));
                    break;
                default:
                    Cut(ref f, y, from, to);
                    break;
            }
        }
    }

    // how far each dot is comes from a product and not from adding up: from very high, adding up would lose the height of a whole wheel
    private void Cut(ref Face f, int y, int from, int to)
    {
        float px = from + 0.5f, py = y + 0.5f, first = f.Iz + f.IzX * px + f.IzY * py, uz = f.U + f.UX * px + f.UY * py, vz = f.V + f.VX * px + f.VY * py;
        int at = y * Wide + from, w = f.Wide, h = f.Tall, tone = f.Tone, veil = f.Veil;
        uint[] art = f.Art[f.Level];
        bool cloud = f.Look == Look.Cloud;
        for (int x = from; x <= to; x++, at++, uz += f.UX, vz += f.VX)
        {
            float iz = first + f.IzX * (x - from), z = 1f / iz;
            if (z >= _deep[at] || iz <= 0f)
                continue;
            if (veil > 0 && Checker[(y & 3) * 4 + (x & 3)] < veil)
                continue;
            int i = (int)(uz * z), j = (int)(vz * z);
            if ((uint)i >= (uint)w)
                i = i < 0 ? 0 : w - 1;
            if ((uint)j >= (uint)h)
                j = j < 0 ? 0 : h - 1;
            uint c = art[j * w + i];
            if (c >> 24 < 128)
                continue;
            _deep[at] = z;
            _mark[at] = cloud ? OwnLight : Plain;
            _lamp[at] = c >> 24 == Picture.Glow ? byte.MaxValue : f.Lamp;
            Sheet[at] = cloud ? _cloud[c & 255] : tone == 256 ? c | Ink.Solid : Ink.Shade(c, tone);
        }
    }

    /// <summary>The rock of the hills: the same piece again and again. And the water that falls, that is the same but running.</summary>
    private void Wall(ref Face f, int y, int from, int to, int run)
    {
        float px = from + 0.5f, py = y + 0.5f, first = f.Iz + f.IzX * px + f.IzY * py, uz = f.U + f.UX * px + f.UY * py, vz = f.V + f.VX * px + f.VY * py;
        int at = y * Wide + from, w = f.Wide, h = f.Tall;
        uint[] art = f.Art[f.Level];
        for (int x = from; x <= to; x++, at++, uz += f.UX, vz += f.VX)
        {
            float iz = first + f.IzX * (x - from), z = 1f / iz;
            if (z >= _deep[at] || iz <= 0f)
                continue;
            int i = (int)MathF.Floor(uz * z) % w, j = ((int)MathF.Floor(vz * z) - run) % h;
            uint c = art[(j < 0 ? j + h : j) * w + (i < 0 ? i + w : i)];
            if (c >> 24 < 128)
                continue;
            _deep[at] = z;
            _mark[at] = Plain;
            _lamp[at] = 0;
            Sheet[at] = Ink.Shade(c, f.Tone);
        }
    }

    /// <summary>The ground, with the size of its drawing chosen in each dot, the water moving and the light of the lamps.</summary>
    private void Ground(ref Face f, int y, int from, int to, float clock)
    {
        float px = from + 0.5f, py = y + 0.5f, first = f.Iz + f.IzX * px + f.IzY * py, uz = f.U + f.UX * px + f.UY * py, vz = f.V + f.VX * px + f.VY * py;
        float near = _lens.Focal / Island.T, seem = 1f / _lens.Nearer;
        float z1 = near * 1.3f, z2 = near * 2.6f, z3 = near * 5.2f, z4 = near * 10.4f;
        int at = y * Wide + from, w = f.Wide, h = f.Tall, tone = f.Tone, least = f.Level, run = (int)(clock * 9f), lampRow = w >> 2, drift = (int)(clock * 2.5f);
        byte[] sea = CloudStuff.Sea[1];
        for (int x = from; x <= to; x++, at++, uz += f.UX, vz += f.VX)
        {
            float iz = first + f.IzX * (x - from), z = 1f / iz;
            if (z >= _deep[at] || iz <= 0f)
                continue;
            int i = (int)(uz * z), j = (int)(vz * z);
            if ((uint)i >= (uint)w)
                i = i < 0 ? 0 : w - 1;
            if ((uint)j >= (uint)h)
                j = j < 0 ? 0 : h - 1;
            int n = Math.Max(least, z < z1 ? 0 : z < z2 ? 1 : z < z3 ? 2 : z < z4 ? 3 : 4);
            uint c = f.Art[n][(j >> n) * (w >> n) + (i >> n)], what = c >> 24;
            if (what == Island.Nothing)
                continue;
            if (what == Island.Water)
            {
                // it takes the color of the sky as it gets farther, and sparkles when it is near
                c = Ink.Mix(c, _glare, Math.Min(130, (int)(z * seem * 1.5f)));
                int wave = (i + run ^ j * 3 - run) & 63;
                if (wave < 3 && z * seem < 80f)
                    c = Ink.Lighten(c, 44);
                _water = true;
            }
            if (_shade > 0)
            {
                // the shadows of the clouds that pass, with a soft edge
                int dim = sea[(j / 5 + drift / 2 & 511) * 512 + (i / 5 + drift & 511)] - 150;
                if (dim > 0)
                    c = c & Ink.Solid | Ink.Shade(c, 256 - Math.Min(_shade, dim * 2)) & 0xffffff;
            }
            _deep[at] = z;
            _mark[at] = what == Island.Water ? Wet : Plain;
            _lamp[at] = what == Picture.Glow ? byte.MaxValue : f.Lamps == null ? (byte)0 : f.Lamps[(j >> 2) * lampRow + (i >> 2)];
            Sheet[at] = tone == 256 ? c | Ink.Solid : Ink.Shade(c, tone);
        }
    }

    // ------------------------------------------------------------------ the sky and its sea of clouds
    private void FillSky(Scene scene, int y)
    {
        int at = y * Wide;
        float sy = y + 0.5f - Tall / 2f, one = 1f / _lens.Focal, flat = 1f / _lens.Stretch, line = -_lens.SinPitch / _lens.CosPitch * _lens.Focal;
        float high = _lens.High - scene.Sea, end = SeaFar * _lens.Nearer;
        byte[][] sea = CloudStuff.Sea;
        float swell = 1.5f / MathF.Max(1f, high);
        for (int x = 0; x < Wide; x++, at++)
        {
            float sx = x + 0.5f - Wide / 2f, u = sx * _lens.CosRoll + sy * _lens.SinRoll, v = (sy * _lens.CosRoll - sx * _lens.SinRoll) * flat;
            float down = _lens.SinPitch + v * one * _lens.CosPitch, z = down > 0.0001f ? high / down : float.MaxValue, there = _deep[at];
            if (there != float.MaxValue && there < z * (1f - swell))
                continue;                               // something that is over the clouds
            if (z > end)
            {
                if (there != float.MaxValue)
                    continue;
                Sheet[at] = AirAt(scene, u, v - line);
                _deep[at] = Sky;
                continue;
            }
            float ahead = (_lens.CosPitch - v * one * _lens.SinPitch) * z, side = u * one * z;
            float wx = _lens.X + ahead * _lens.AheadX + side * _lens.SideX, wy = _lens.Y + ahead * _lens.AheadY + side * _lens.SideY;
            int light = SeaAt(sea, wx, wy, z * one * CloudStuff.SeaDots, scene.Clock);
            if (there != float.MaxValue && there < z * (1f - (light - 104) * swell / 151f))
                continue;                               // each heap of clouds covers a little more or a little less of the rock
            _deep[at] = z;
            _mark[at] = OwnLight;
            Sheet[at] = _cloud[light];
        }
    }

    /// <summary>The color of the sky so many dots to the right of where whoever looks is turned to, and so many under the horizon.</summary>
    private uint AirAt(Scene scene, float right, float under)
    {
        float scale = Lens.Round / MathF.Tau / _lens.Focal;
        int row = Math.Min((int)(under * scale) + Skyline.Level, Skyline.Tall - 1), col = (int)MathF.Floor(_lens.Heading / MathF.Tau * Skyline.Wide + right * scale) % Skyline.Wide;
        if (col < 0)
            col += Skyline.Wide;
        return scene.Turn > 0 && scene.Next is { } next ? Ink.Mix(scene.Sky.At(row, col), next.At(row, col), scene.Turn) : scene.Sky.At(row, col);
    }

    /// <summary>How much light the sea of clouds gets at a point: the heaps that pass, on others much bigger that go the other way.</summary>
    private static int SeaAt(byte[][] sea, float x, float y, float texel, float clock)
    {
        int n = texel < 1.6f ? 0 : texel < 3.2f ? 1 : texel < 6.4f ? 2 : 3, mask = (CloudStuff.SeaSide >> n) - 1, wide = CloudStuff.SeaSide >> n;
        int i = (int)MathF.Floor(x * CloudStuff.SeaDots + clock * 3f) >> n, j = (int)MathF.Floor(y * CloudStuff.SeaDots) >> n;
        int a = texel > 14f ? 128 : sea[n][(j & mask) * wide + (i & mask)];
        int k = (int)MathF.Floor(x * 1.7f - clock * 0.8f), l = (int)MathF.Floor(y * 1.7f + 300f);
        int b = sea[1][(l & 511) * 512 + (k & 511)];
        return Math.Clamp((a * 5 + b * 3 >> 3) + 14, 0, 255);
    }

    /// <summary>How light each dot of a row is.</summary>
    private void Weigh(int y)
    {
        for (int at = y * Wide, end = at + Wide; at < end; at++)
        {
            uint c = Sheet[at];
            _light[at] = (byte)((c & 255) * 77 + (c >> 8 & 255) * 151 + (c >> 16 & 255) * 28 >> 8);
        }
    }

    /// <summary>
    /// Between the map and what stands goes a drawing: lines of pencil and some shade on paper, with a memory of its colors. The paint
    /// comes back like water, with an edge that is never straight. Whoever moves is put on top later, so they are never a drawing.
    /// </summary>
    private void Sketch(int y)
    {
        int at = y * Wide;
        float sy = y + 0.5f - Tall / 2f, one = 1f / _lens.Focal, flat = 1f / _lens.Stretch, wide = 1f / _swell.Wide;
        uint paper = Ink.Of(250, 241, 219), pencil = Ink.Of(72, 62, 74);
        byte[] rough = CloudStuff.Sea[1];
        for (int x = 0; x < Wide; x++, at++)
        {
            float z = _deep[at];
            if (z >= Sky)
                continue;
            float sx = x + 0.5f - Wide / 2f, u = sx * _lens.CosRoll + sy * _lens.SinRoll, v = (sy * _lens.CosRoll - sx * _lens.SinRoll) * flat;
            float ahead = (_lens.CosPitch - v * one * _lens.SinPitch) * z, side = u * one * z;
            float wx = _lens.X + ahead * _lens.AheadX + side * _lens.SideX, wy = _lens.Y + ahead * _lens.AheadY + side * _lens.SideY, dx = wx - _swell.Middle.X, dy = wy - _swell.Middle.Y;
            float far = MathF.Sqrt(dx * dx + dy * dy), part = (_swell.Radius - far) * wide;
            if (far > _swell.Paper + 2f || part > 1.1f)
                continue;
            int grain = rough[((int)MathF.Floor(wy * 14f) & 511) * 512 + ((int)MathF.Floor(wx * 14f) & 511)] - 150;
            float drawn = Math.Clamp((_swell.Paper - far + grain * 0.02f) * 0.45f, 0f, 1f), painted = Math.Clamp((part - 0.62f + grain * 0.0022f) * 4f, 0f, 1f);
            if (drawn <= 0f || painted >= 1f)
                continue;
            uint c = Sheet[at];
            int light = _light[at], edge = (x > 0 ? Math.Abs(light - _light[at - 1]) : 0) + (y > 0 ? Math.Abs(light - _light[at - Wide]) : 0);
            uint art = Ink.Mix(paper, c, 44);
            if (light < 116)
            {
                // the shade goes with the ground and not with the window, and its lines are never too close
                int close = Math.Max(1, (int)(_lens.Focal / z * 0.2f));
                close = 1 << 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)close);
                float high = _lens.High - (_lens.SinPitch + v * one * _lens.CosPitch) * z;
                int way = (int)MathF.Floor((wx + wy + high) * close), other = (int)MathF.Floor((wx - wy + high) * close);
                art = Ink.Shade(art, (way & 1) == 0 ? light < 64 ? 186 : 214 : light < 64 && (other & 1) == 0 ? 208 : 240);
            }
            if (edge > 22)
                art = Ink.Mix(art, pencil, Math.Min(224, (edge - 16) * 7));
            // where the paint is still wet it is a little darker
            if (painted > 0f)
                art = Ink.Mix(art, painted < 0.8f ? Ink.Shade(c, 226) : c, (int)(painted * 256f));
            Sheet[at] = drawn < 1f ? Ink.Mix(c, art, (int)(drawn * 256f)) : art;
        }
    }

    // ------------------------------------------------------------------ what goes on top
    /// <summary>The shadow of a vehicle on whatever is under it.</summary>
    private void Shade(Vector3 at, float radius)
    {
        if (!_lens.See(at.X, at.Y, at.Z, out float u, out float v, out float z) || z < 1.5f || z > 120f * _lens.Nearer)
            return;
        Vector2 mid = _lens.Tilt(u, v);
        float rx = radius * _lens.Focal / z, ry = rx * Math.Clamp((_lens.High - at.Z) / z, 0.12f, 1f) * _lens.Stretch;
        for (int y = Math.Max(0, (int)(mid.Y - ry)); y <= Math.Min(Tall - 1, mid.Y + ry); y++)
        {
            for (int x = Math.Max(0, (int)(mid.X - rx)); x <= Math.Min(Wide - 1, mid.X + rx); x++)
            {
                float dx = (x + 0.5f - mid.X) / rx, dy = (y + 0.5f - mid.Y) / ry;
                int spot = y * Wide + x;
                if (dx * dx + dy * dy < 1f && (_mark[spot] is Plain or Wet) && MathF.Abs(_deep[spot] - z) < radius * 1.6f + 1f)
                    Sheet[spot] = Ink.Shade(Sheet[spot], 158);
            }
        }
    }

    /// <summary>A puff of cloud: round, with the light above it and its own shadow below.</summary>
    private void Puff(in Dot p)
    {
        float r = MathF.Max(0.7f, p.Side / 2f);
        for (int y = Math.Max(0, (int)MathF.Ceiling(p.Y - r - 0.5f)); y <= Math.Min(Tall - 1, (int)MathF.Floor(p.Y + r - 0.5f)); y++)
        {
            float v = (y + 0.5f - p.Y) / r, half = r * MathF.Sqrt(MathF.Max(0f, 1f - v * v));
            int from = Math.Max(0, (int)MathF.Ceiling(p.X - half - 0.5f)), to = Math.Min(Wide - 1, (int)MathF.Floor(p.X + half - 0.5f)), at = y * Wide + from;
            for (int x = from; x <= to; x++, at++)
            {
                if (p.Z >= _deep[at])
                    continue;
                float lit = -v * 0.9f - (x + 0.5f - p.X) / r * 0.42f;
                _deep[at] = p.Z;
                Sheet[at] = _cloud[Math.Max(0, (int)(p.Color & 255) - (lit > 0.1f ? 0 : lit > -0.42f ? 22 : lit > -0.74f ? 50 : 82))];
                _mark[at] = OwnLight;
                _lamp[at] = 0;
            }
        }
    }

    /// <summary>A dot through which one sees what is far behind, between two of the same thing, is only a hole between its cubes: it is closed.</summary>
    private void Mend(int y)
    {
        const float same = 0.3f;
        int row = y * Wide;
        for (int x = 1; x < Wide - 1; x++)
        {
            int at = row + x, a = at - 1, b = at + 1;
            if (_mark[a] != Outlined || _mark[b] != Outlined || !Is(a, b))
            {
                (a, b) = (at - Wide, at + Wide);
                if (y == 0 || y == Tall - 1 || _mark[a] != Outlined || _mark[b] != Outlined || !Is(a, b))
                    continue;
            }
            int near = _deep[a] < _deep[b] ? a : b;
            (_deep[at], Sheet[at], _mark[at], _lamp[at]) = (_deep[near], Sheet[near], Outlined, _lamp[near]);

            bool Is(int one, int other) => _deep[at] - MathF.Max(_deep[one], _deep[other]) > same && MathF.Abs(_deep[one] - _deep[other]) < same;
        }
    }

    private void Plant(in Dot p)
    {
        if (p.Ball)
        {
            Puff(p);
            return;
        }
        float half = p.Side / 2f;
        int x0 = (int)MathF.Floor(p.X - half + 0.5f), y0 = (int)MathF.Floor(p.Y - half + 0.5f), side = Math.Max(1, (int)MathF.Ceiling(p.Side - 0.2f));
        int left = Math.Max(0, x0), right = Math.Min(Wide, x0 + side);
        for (int y = Math.Max(0, y0); y < Math.Min(Tall, y0 + side); y++)
        {
            int at = y * Wide + left;
            for (int x = left; x < right; x++, at++)
            {
                if (p.Z >= _deep[at] || p.Veil > 0 && Checker[(y & 3) * 4 + (x & 3)] < p.Veil)
                    continue;
                _deep[at] = p.Z;
                Sheet[at] = p.Color;
                _mark[at] = p.Edge ? Outlined : Plain;
                _lamp[at] = p.Lit;
            }
        }
    }

    // ------------------------------------------------------------------ the light and the air
    private void Finish(in SkyLight light, int y)
    {
        uint warm = Ink.Of(255, 222, 164);
        float seem = 1f / _lens.Nearer;
        bool plain = (light.Tone & 0xffffff) == 0xffffff, dark = light.Lamps > 0;
        int row = y * Wide;
        for (int x = 0; x < Wide; x++)
        {
            int at = row + x;
            float z = _deep[at];
            if (z >= Sky)
                continue;
            byte mark = _mark[at];
            uint c = Sheet[at];
            if (mark != OwnLight && !plain)
            {
                int lamp = dark ? _lamp[at] * light.Lamps >> 8 : 0;
                c = Ink.Dyed(c, lamp > 0 ? Ink.Mix(light.Tone, warm, lamp) : light.Tone);
            }
            if (mark == Outlined && IsRim(at, x, y, z))
                c = Ink.Shade(c, 80);
            if (z * seem > light.From)
            {
                float far = (z * seem - light.From) * light.Thick;
                c = Ink.Mix(c, light.Haze, mark == OwnLight ? (int)(240f * far / (far + 165f)) : Math.Min(236, (int)far));
            }
            Sheet[at] = c | Ink.Solid;
        }
    }

    private bool IsRim(int at, int x, int y, float z)
    {
        float more = z + 0.9f;
        return x > 0 && _deep[at - 1] > more || x < Wide - 1 && _deep[at + 1] > more || y > 0 && _deep[at - Wide] > more || y < Tall - 1 && _deep[at + Wide] > more;
    }
}
