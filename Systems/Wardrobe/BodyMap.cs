using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>What one pixel of a villager is.</summary>
internal enum BodyPart : byte { Nothing, Other, Skin, Hair, Top, Bottom, Shoe, Neckline }

/// <summary>How one picture of a sheet stands: the side it shows (0 front, 1 right, 2 behind, 3 left) and how far its head moved.</summary>
internal readonly record struct BodyPose(int Side, int Dx, int Dy, bool IsKnown);

/// <summary>
/// A villager's whole sheet, understood pixel by pixel: which ones are skin, hair, shirt, trousers and shoes, in the
/// sixteen pictures of walking and in all the special ones (the guitar, the flute, the camera...). Whatever does not
/// belong to the clothes they walk in is left alone: a guitar stays a guitar and a wedding dress stays a wedding dress.
/// </summary>
internal sealed class BodyMap
{
    internal const int Wide = 16, Tall = 32, Walking = 16;

    /// <summary>Wheelchair and cape: things some villagers never take off, by the look of their colours.</summary>
    private static readonly Dictionary<string, Func<Color, bool>> NotClothes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["George"] = c => Math.Abs(c.R - c.G) < 4 && Math.Abs(c.G - c.B) < 4 || c.B > c.R + 28 && c.B > c.G + 28,
        ["Marlon"] = c => c.R > c.G * 2.2f && c.R > c.B * 2f,
    };

    /// <summary>The Wizard's hair shares its greys with the robe: only the purples are hair.</summary>
    private static readonly Dictionary<string, Func<Color, bool>> OnlyHair = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Wizard"] = c => c.B > 60 && c.B > c.R * 1.25f && c.R > c.G * 3,
    };

    private static readonly int[] Bounces = { 0, 1, -1, 2, -2, 3 };

    private readonly Color[] _sheet;
    private readonly int _width;
    private readonly Func<Color, bool> _notClothes;

    /// <summary>How much of what is under the neck has to be the clothes they walk in: less for the game's own villagers, whose other clothes are listed.</summary>
    private readonly float _enough;

    /// <summary>The six heads a special picture is compared with: nothing, hair (1) and skin (2), and the worth of each head.</summary>
    private readonly byte[]?[] _heads = new byte[6][];
    private readonly int[] _worth = new int[6];

    private readonly Dictionary<uint, int> _top = new(), _bottom = new(), _shoe = new();
    private readonly HashSet<uint> _skin = new(), _hair = new();

    internal readonly int Columns, Frames;
    internal readonly BodySize Size;
    internal readonly BodyPart[] Parts;
    internal readonly BodyPose[] Poses;

    /// <summary>The first of the eight columns a shirt covers, seen from each side.</summary>
    internal readonly int[] Chest = new int[4];

    internal Color[] SkinTones { get; private set; } = Array.Empty<Color>();
    internal Color[] ShoeTones { get; private set; } = Array.Empty<Color>();
    internal bool WearsSkirt { get; private set; }

    private BodyMap(string who, BodySize size, bool isKnown, Color[] sheet, int width, int height)
    {
        _sheet = sheet;
        _width = width;
        Size = size;
        Columns = width / Wide;
        Frames = Columns * (height / Tall);
        Parts = new BodyPart[sheet.Length];
        Poses = new BodyPose[Frames];
        _notClothes = isKnown && NotClothes.TryGetValue(who, out var skip) ? skip : _ => false;
        FindSkin();
        FindHair(isKnown && OnlyHair.TryGetValue(who, out var only) ? only : null);
        CountClothes();
        FindChest();
        FindShoes();
        WearsSkirt = who != "George" && (isKnown && who is "Marnie" or "Wizard" || LooksLikeSkirt());
        HashSet<int>? others = BodyLooks.OtherClothes(who);
        _enough = others == null ? .55f : .40f;
        for (int f = 0; f < Frames; f++)
        {
            if (others != null && others.Contains(f))
                continue;
            Poses[f] = (isKnown ? BodyLooks.Told(who, f) : null) ?? FindPose(f);
            if (Poses[f].IsKnown)
                Sort(f);
        }
    }

    /// <summary>Reads a sheet, or returns nothing when nobody can be made out in it.</summary>
    internal static BodyMap? Of(string who, Color[] sheet, int width, int height)
    {
        if (width < Wide * 4 || height < Tall * 4 || BodyLooks.Measure(who, sheet, width, height, out bool isKnown) is not { } size)
            return null;
        var map = new BodyMap(who, size, isKnown, sheet, width, height);
        return map.SkinTones.Length == 0 ? null : map;
    }

    /// <summary>Where a pixel of a picture is in the sheet.</summary>
    internal int At(int frame, int x, int y) => (frame / Columns * Tall + y) * _width + frame % Columns * Wide + x;

    private Color Look(int frame, int x, int y) => _sheet[At(frame, x, y)];

    private bool IsClothes(Color c) => c.A > 0 && !_skin.Contains(c.PackedValue) && !_notClothes(c);

    /// <summary>The skin: the warmest common tone between the eyes and the neck, and its lights and shades on face, arms and legs.</summary>
    private void FindSkin()
    {
        var behind = new Dictionary<uint, int>();
        for (int y = 0; y < Size.Neck - 3; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                if (Look(8, x, y).A > 0)
                    BodyTones.Add(behind, Look(8, x, y).PackedValue);
            }
        }

        var face = new Dictionary<uint, int>();
        uint common = 0;
        int most = 0;
        for (int y = Size.Eyes; y < Size.Neck; y++)
        {
            for (int x = 4; x < 12; x++)
            {
                Color c = Look(0, x, y);
                if (c.A == 0 || behind.GetValueOrDefault(c.PackedValue) >= 6)
                    continue;
                Vector3 v = BodyTones.Hsv(c);
                if (v.X is >= .14f and <= .94f || v.Z <= .33f || v.Y <= .10f)
                    continue;
                int count = BodyTones.Add(face, c.PackedValue);
                if (count > most)
                {
                    most = count;
                    common = c.PackedValue;
                }
            }
        }

        if (most == 0)
            return;

        var onFace = new HashSet<uint>();
        var aside = new Dictionary<uint, int>();
        var inside = new Dictionary<uint, int>();
        for (int side = 0; side < 4; side++)
        {
            for (int y = 0; y < Tall; y++)
            {
                for (int x = 0; x < Wide; x++)
                {
                    Color c = Look(side * 4, x, y);
                    if (c.A == 0)
                        continue;
                    if (y >= Size.Eyes - 3 && y < Size.Neck)
                        onFace.Add(c.PackedValue);
                    else if (y >= Size.Neck && side is 0 or 2)
                        BodyTones.Add(x is < 5 or > 10 ? aside : inside, c.PackedValue);
                }
            }
        }

        Vector3 skin = BodyTones.Hsv(new Color { PackedValue = common });
        var seen = new HashSet<uint>();
        foreach (Color c in _sheet)
        {
            if (c.A == 0 || !seen.Add(c.PackedValue) || !BodyTones.IsAlike(BodyTones.Hsv(c), skin) || _notClothes(c))
                continue;
            int outer = aside.GetValueOrDefault(c.PackedValue), inner = inside.GetValueOrDefault(c.PackedValue);
            if (onFace.Contains(c.PackedValue) && inner <= Math.Max(14, outer * 2) || outer > inner * 1.5f)
                _skin.Add(c.PackedValue);
        }

        _skin.Add(common);
        SkinTones = _skin.Select(t => new Color { PackedValue = t }).OrderBy(BodyTones.Light).ToArray();
    }

    private void FindHair(Func<Color, bool>? only)
    {
        for (int y = 0; y < Size.Neck - 3; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                Color c = Look(8, x, y);
                if (c.A > 0 && !_skin.Contains(c.PackedValue) && (only == null || only(c)))
                    _hair.Add(c.PackedValue);
            }
        }
    }

    /// <summary>How far the head of a walking picture is above or below the one that stands still.</summary>
    private int Bounce(int frame, int side)
    {
        int best = -1, by = 0;
        foreach (int dy in Bounces)
        {
            int same = Same(frame, side, 0, dy);
            if (same > best)
            {
                best = same;
                by = dy;
            }
        }

        return by;
    }

    /// <summary>How many pixels of the head are the same as in the standing picture of that side, moved this much.</summary>
    private int Same(int frame, int side, int dx, int dy)
    {
        int same = 0;
        for (int y = 2; y < Size.Neck - 1; y++)
        {
            if (y + dy is < 0 or >= Tall)
                continue;
            int a = At(side * 4, 0, y), b = At(frame, 0, y + dy);
            for (int x = Math.Max(0, -dx); x < Math.Min(Wide, Wide - dx); x++)
            {
                if (_sheet[a + x].A > 0 && _sheet[a + x].PackedValue == _sheet[b + x + dx].PackedValue)
                    same++;
            }
        }

        return same;
    }

    /// <summary>Which colours make the shirt, the trousers and the shoes they walk in.</summary>
    private void CountClothes()
    {
        for (int f = 0; f < Math.Min(Walking, Frames); f++)
        {
            int dy = Bounce(f, f / 4);
            for (int y = 0; y < Tall; y++)
            {
                int row = y - dy;
                Dictionary<uint, int>? kind = row >= Size.Neck + 1 && row < Size.Waist - 1 ? _top
                    : row >= Size.Waist && row < Size.Ankle ? _bottom
                    : row >= Size.Ankle ? _shoe : null;
                if (kind == null)
                    continue;
                for (int x = 0; x < Wide; x++)
                {
                    Color c = Look(f, x, y);
                    if (IsClothes(c))
                        BodyTones.Add(kind, c.PackedValue);
                }
            }
        }
    }

    private void FindChest()
    {
        for (int side = 0; side < 4; side++)
        {
            float sum = 0;
            int rows = 0;
            for (int y = Size.Waist - 2; y < Size.Waist + 2; y++)
            {
                int first = -1, last = -1;
                for (int x = 0; x < Wide; x++)
                {
                    if (!IsClothes(Look(side * 4, x, y)))
                        continue;
                    if (first < 0)
                        first = x;
                    last = x;
                }

                if (first < 0)
                    continue;
                sum += (first + last + 1) / 2f;
                rows++;
            }

            Chest[side] = rows == 0 ? 4 : (int)Math.Floor(sum / rows + .5f) - 4;
        }
    }

    /// <summary>Their own four tones of shoe, from dark to light, for when their legs are drawn anew.</summary>
    private void FindShoes()
    {
        var tones = new List<Color>();
        for (int side = 0; side < 4; side++)
        {
            for (int y = Size.Ankle; y < Tall; y++)
            {
                for (int x = 0; x < Wide; x++)
                {
                    Color c = Look(side * 4, x, y);
                    if (IsClothes(c) && _shoe.GetValueOrDefault(c.PackedValue) > _bottom.GetValueOrDefault(c.PackedValue) * .5f)
                        tones.Add(c);
                }
            }
        }

        if (tones.Count < 4)
        {
            ShoeTones = new[] { new Color(60, 34, 20), new Color(110, 66, 36), new Color(160, 100, 56), new Color(206, 140, 80) };
            return;
        }

        tones.Sort((a, b) => BodyTones.Light(a).CompareTo(BodyTones.Light(b)));
        ShoeTones = new[] { .05f, .4f, .7f, .95f }.Select(k => tones[Math.Min(tones.Count - 1, (int)(k * tones.Count))]).ToArray();
    }

    /// <summary>A skirt goes from side to side; trousers show the dark line between the legs.</summary>
    private bool LooksLikeSkirt()
    {
        Span<float> middle = stackalloc float[3];
        bool isWhole = false;
        for (int k = 0; k < 3; k++)
        {
            int y = Size.Waist + 2 + k, first = -1, last = -1, count = 0;
            float lightest = 1f, centre = float.MaxValue;
            for (int x = 0; x < Wide && y < Tall; x++)
            {
                Color c = Look(0, x, y);
                if (!IsClothes(c) || !_bottom.ContainsKey(c.PackedValue))
                    continue;
                if (first < 0)
                    first = x;
                last = x;
                count++;
                lightest = Math.Max(lightest, BodyTones.Light(c));
                if (x is 7 or 8)
                    centre = Math.Min(centre, BodyTones.Light(c));
            }

            middle[k] = centre == float.MaxValue ? 0f : centre / lightest;
            if (k == 1)
                isWhole = count >= 8 && last - first + 1 == count;
        }

        return middle[0] >= .40f && isWhole && middle[1] >= .45f && (middle[2] >= .40f || middle[2] == 0f);
    }

    private BodyPose FindPose(int frame)
    {
        int filled = 0;
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
                filled += Look(frame, x, y).A > 0 ? 1 : 0;
        }

        // nobody there, or one of the plain squares that fill the end of some sheets
        if (filled is < 30 or > 430)
            return default;
        if (frame < Walking)
            return new BodyPose(frame / 4, 0, Bounce(frame, frame / 4), true);

        int best = -1;
        BodyPose pose = default;
        for (int side = 0; side < 4; side++)
        {
            for (int dy = -6; dy < 12; dy++)
            {
                for (int k = 0; k < 9; k++)
                {
                    int dx = k == 0 ? 0 : (k + 1) / 2 * (k % 2 == 1 ? 1 : -1);
                    int same = Same(frame, side, dx, dy);
                    if (same <= best)
                        continue;
                    best = same;
                    pose = new BodyPose(side, dx, dy, true);
                }
            }
        }

        int whole = 0;
        for (int y = 2; y < Size.Neck - 1; y++)
        {
            for (int x = 0; x < Wide; x++)
                whole += Look(pose.Side * 4, x, y).A > 0 ? 1 : 0;
        }

        if (best >= whole * .45f)
            return pose;
        return FindByShape(frame) ?? (best >= whole * .30f ? pose : default);
    }

    private byte[] KindsOf(int frame, bool turned)
    {
        byte[] kinds = new byte[Wide * Tall];
        for (int i = 0; i < kinds.Length; i++)
        {
            Color c = Look(frame, turned ? Wide - 1 - i % Wide : i % Wide, i / Wide);
            kinds[i] = c.A == 0 ? (byte)0 : _skin.Contains(c.PackedValue) ? (byte)2 : (byte)1;
        }

        return kinds;
    }

    /// <summary>
    /// For the heads that were drawn anew, or the other way round: tells how they stand by where there is skin and where
    /// hair, colours aside.
    /// </summary>
    private BodyPose? FindByShape(int frame)
    {
        byte[] kinds = KindsOf(frame, turned: false);
        int face = 0;
        for (int y = 0; y < Size.Neck + 4 && y < Tall; y++)
        {
            for (int x = 4; x < 12; x++)
                face += kinds[y * Wide + x] == 2 ? 1 : 0;
        }

        float best = .60f;
        BodyPose? pose = null;
        for (int k = 0; k < 6; k++)
        {
            int side = k < 4 ? k : (k - 4) * 2;       // the front and the back, also turned over
            if (side == 2 && face >= 6)
                continue;
            if (_heads[k] == null)
            {
                _heads[k] = KindsOf(side * 4, turned: k >= 4);
                for (int i = 2 * Wide; i < (Size.Neck - 1) * Wide; i++)
                    _worth[k] += _heads[k]![i] == 2 ? 3 : _heads[k]![i];
            }

            byte[] head = _heads[k]!;
            for (int dy = -6; dy < 12; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int sum = 0;
                    for (int y = Math.Max(2, -dy); y < Size.Neck - 1 && y + dy < Tall; y++)
                    {
                        int a = y * Wide, b = (y + dy) * Wide + dx;
                        for (int x = Math.Max(0, -dx); x < Math.Min(Wide, Wide - dx); x++)
                        {
                            byte one = head[a + x], other = kinds[b + x];
                            sum += one == other ? (one == 2 ? 3 : one) : one == 0 || other == 0 ? -1 : -2;
                        }
                    }

                    float like = sum / (float)Math.Max(1, _worth[k]) - (Math.Abs(dx) + Math.Abs(dy)) * .001f;
                    if (like <= best)
                        continue;
                    best = like;
                    pose = new BodyPose(side, dx + (k >= 4 ? 8 - 2 * Chest[side] : 0), dy, true);
                }
            }
        }

        return pose;
    }

    /// <summary>Tells apart every pixel of one picture. If they are wearing something else in it, the picture is let be.</summary>
    private void Sort(int frame)
    {
        BodyPose pose = Poses[frame];
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                Color c = Look(frame, x, y);
                if (c.A > 0)
                    Parts[At(frame, x, y)] = PartOf(pose, x, y - pose.Dy, c);
            }
        }

        if (Size.LongHair)
            LetHairFall(frame, pose);
        else if (Size.Neck - 1 + pose.Dy is >= 0 and < Tall)
        {
            for (int x = 0; x < Wide; x++)
            {
                int i = At(frame, x, Size.Neck - 1 + pose.Dy);
                if (Parts[i] == BodyPart.Top && _hair.Contains(_sheet[i].PackedValue))
                    Parts[i] = BodyPart.Hair;
            }
        }

        if (frame < Walking)
            return;
        int clothes = 0, others = 0;
        for (int y = Math.Max(0, Size.Neck + 1 + pose.Dy); y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                int i = At(frame, x, y);
                if (Parts[i] is BodyPart.Top or BodyPart.Bottom or BodyPart.Shoe)
                    clothes++;
                else if (Parts[i] == BodyPart.Other && !_notClothes(_sheet[i]))
                    others++;
            }
        }

        if (clothes < Math.Max(10, (clothes + others) * _enough))
            Poses[frame] = default;
    }

    private BodyPart PartOf(BodyPose pose, int x, int row, Color c)
    {
        uint tone = c.PackedValue;
        bool isSkin = _skin.Contains(tone);
        if (row < Size.Neck - 1)
            return isSkin ? BodyPart.Skin : BodyPart.Hair;
        if (isSkin)
        {
            // the skin a neckline shows (not a hand passing in front) can be covered by a higher collar
            int across = x - pose.Dx - Chest[pose.Side];
            bool isNeckline = pose.Side is 0 or 2 && across is >= 0 and < 8 && row - Size.Neck is >= 0 and < 5
                && x - pose.Dx is >= 0 and < Wide && Look(pose.Side * 4, x - pose.Dx, row).PackedValue == tone;
            return isNeckline ? BodyPart.Neckline : BodyPart.Skin;
        }

        if (_notClothes(c))
            return BodyPart.Other;
        int top = _top.GetValueOrDefault(tone), bottom = _bottom.GetValueOrDefault(tone), shoe = _shoe.GetValueOrDefault(tone);
        if (top + bottom + shoe == 0)
            return _hair.Contains(tone) ? BodyPart.Hair : BodyPart.Other;

        BodyPart part = row < Size.Waist - 1 ? BodyPart.Top
            : row < Size.Waist + 3 && top > 0 && bottom <= top * .34f ? BodyPart.Top      // sleeves and tails hang lower
            : row < Size.Waist ? (top >= bottom || WearsSkirt ? BodyPart.Top : BodyPart.Bottom)
            : row < Size.Ankle ? (row >= Size.Ankle - 3 && shoe > bottom * 2 ? BodyPart.Shoe : BodyPart.Bottom)
            : BodyPart.Shoe;
        return part == BodyPart.Top && top == 0 && bottom == 0 ? BodyPart.Other : part;
    }

    /// <summary>Long hair goes on over the clothes as long as it is joined to the head.</summary>
    private void LetHairFall(int frame, BodyPose pose)
    {
        int from = Size.Neck - 2 + pose.Dy;
        if (from is < 0 or >= Tall)
            return;
        var open = new Stack<Point>();
        for (int x = 0; x < Wide; x++)
        {
            if (Parts[At(frame, x, from)] == BodyPart.Hair)
                open.Push(new Point(x, from));
        }

        while (open.Count > 0)
        {
            Point at = open.Pop();
            for (int k = 0; k < 3; k++)
            {
                int x = at.X + (k == 0 ? 1 : k == 1 ? -1 : 0), y = at.Y + (k == 2 ? 1 : 0);
                if (x is < 0 or >= Wide || y is < 0 or >= Tall)
                    continue;
                int i = At(frame, x, y);
                uint tone = _sheet[i].PackedValue;
                if (Parts[i] is not (BodyPart.Top or BodyPart.Bottom) || !_hair.Contains(tone) || _bottom.GetValueOrDefault(tone) > 24)
                    continue;
                Parts[i] = BodyPart.Hair;
                open.Push(new Point(x, y));
            }
        }
    }

    /// <summary>Which step of the walk a picture takes from the waist down, or nothing when the legs do something else.</summary>
    internal int? StepOf(int frame)
    {
        if (frame < Walking)
            return frame % 4;
        BodyPose pose = Poses[frame];
        if (!pose.IsKnown || pose.Dx != 0)
            return null;
        for (int step = 0; step < 4; step++)
        {
            int walk = pose.Side * 4 + step;
            if (Poses[walk].Dy != pose.Dy)
                continue;
            int same = 0, all = 0;
            for (int y = Size.Waist + pose.Dy; y < Tall; y++)
            {
                for (int x = 0; x < Wide; x++)
                {
                    all++;
                    Color a = Look(walk, x, y), b = Look(frame, x, y);
                    same += a.PackedValue == b.PackedValue || a.A == 0 && b.A == 0 ? 1 : 0;
                }
            }

            if (same > all * .94f)
                return step;
        }

        return null;
    }
}
