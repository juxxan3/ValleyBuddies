using System;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The portrait of a grown child, made from the small drawing that walks around: the same hair, skin, eyes and clothes, four times bigger
/// and with soft edges, and a face painted on top. Glasses, beards and the rest go over that face. Six faces in the order of the game:
/// calm, happy, sad, surprised, tender and serious.
/// </summary>
internal static class PaintedPortrait
{
    private const int Small = 16, Cell = 64, Wide = Cell * 2, Tall = Cell * 3;
    private enum Mood { Calm, Happy, Sad, Surprised, Tender, Serious }

    /// <summary>What they wear on the face, by its number in the game.</summary>
    internal enum Wear { None, Thing, Beard, Glasses, Lipstick }

    internal static Wear WearOf(int accessory) => accessory switch
    {
        < 0 or 11 => Wear.None,
        <= 5 or >= 19 and <= 22 => Wear.Beard,
        8 or 10 or 13 or 15 or 17 or 25 => Wear.Glasses,
        9 or 24 or 28 => Wear.Lipstick,
        _ => Wear.Thing
    };

    // how the brows go, from the outer end to the nose
    private static readonly int[][] Brows =
    {
        new[] { 1, 0, 0, -1, -1, 0, 0 }, new[] { 1, 0, 0, -1, -1, 0, 0 }, new[] { 2, 1, 1, 0, 0, -1, -1 },
        new[] { -1, -2, -2, -3, -3, -2, -2 }, new[] { 1, 0, 0, -1, -1, 0, 0 }, new[] { -1, -1, 0, 0, 1, 2, 2 }
    };
    private static readonly int[] ClosedEye = { 4, 3, 2, 1, 1, 2, 3, 4 };
    private static readonly Color Lash = new(15, 10, 8);

    /// <param name="plain">The drawing without anything on the face.</param>
    /// <param name="dressed">The drawing as they go around.</param>
    internal static Color[] Paint(Color[] plain, Color[] dressed, int sheetWide, GrownChildAppearance look, Color iris)
    {
        // the eyes of a man are one row above those of a woman
        int top = EyesAt(plain, sheetWide, iris, look.IsMale) - 10;
        bool isTopFree = true;
        for (int x = 0; x < Small; x++)
            isTopFree &= plain[top * sheetWide + x].A == 0;
        int up = isTopFree ? 1 : 0, eyeRow = 10 - up;
        Color[] small = Cut(plain, sheetWide, top, up);

        Color[]? tones = GrownChildSpriteBaker.SkinTones(look.SkinIndex);
        Color skin = tones?[2] ?? small[(eyeRow + 1) * Small + 7], shade = new((int)(skin.R * 0.75f), (int)(skin.G * 0.48f), (int)(skin.B * 0.6f));
        Color rim = tones?[0] ?? Color.Transparent, brow = Color.Lerp(small[2 * Small + 7].A > 0 ? small[2 * Small + 7] : new Color(60, 40, 34), new Color(20, 10, 14), 0.35f);

        Wear wear = ReferenceEquals(plain, dressed) ? Wear.None : WearOf(look.AccessoryIndex);
        Color[]? worn = null;
        Color? lipstick = null;
        if (wear != Wear.None)
        {
            Color[] with = Cut(dressed, sheetWide, top, up);
            for (int i = 0; i < with.Length; i++)
            {
                if (with[i] == small[i])
                    with[i] = default;
            }
            if (wear == Wear.Lipstick)
                lipstick = Reddest(with, eyeRow + 2);
            else
                worn = Double(Double(with, Small), Small * 2);
        }

        bool left = Same(small[eyeRow * Small + 6], iris, 60), right = Same(small[eyeRow * Small + 9], iris, 60);
        if (left)
            Shut(small, eyeRow, 5, skin);
        if (right)
            Shut(small, eyeRow, 9, skin);
        if (look.IsMale)
        {
            // the lashes of a man reach his temples, and big they are two black squares
            foreach (int x in new[] { 4, 11 })
            for (int y = eyeRow - 1; y <= eyeRow; y++)
            {
                if (small[y * Small + x] == Lash)
                    small[y * Small + x] = skin;
            }
        }

        Color[] big = Double(Double(small, Small), Small * 2);
        Soften(big, skin, shade, rim);

        var all = new Color[Wide * Tall];
        for (int mood = 0; mood < 6; mood++)
        {
            var face = (Color[])big.Clone();
            var brush = new Brush(face, big, skin, shade, iris, brow, lipstick, look.IsMale);
            int eye = eyeRow * 4;
            if (left)
                brush.Eye((Mood)mood, 20, false, eye);
            if (right)
                brush.Eye((Mood)mood, 36, true, eye);
            brush.NoseAndMouth((Mood)mood, eye, false);
            if (worn != null)
            {
                PutOn(face, worn, wear, eye);
                if (wear == Wear.Beard)
                    brush.NoseAndMouth((Mood)mood, eye, true);
            }
            for (int y = 0; y < Cell; y++)
                Array.Copy(face, y * Cell, all, (mood / 2 * Cell + y) * Wide + mood % 2 * Cell, Cell);
        }
        return all;
    }

    private static bool Same(Color one, Color other, int slack) => one.A > 0 && Math.Abs(one.R - other.R) + Math.Abs(one.G - other.G) + Math.Abs(one.B - other.B) < slack;

    /// <summary>The first row of the drawing where their eyes are.</summary>
    private static int EyesAt(Color[] sheet, int sheetWide, Color iris, bool isMale)
    {
        for (int y = 10; y <= 13; y++)
        {
            if (Same(sheet[y * sheetWide + 6], iris, 12) && Same(sheet[(y + 1) * sheetWide + 6], iris, 12) || Same(sheet[y * sheetWide + 9], iris, 12) && Same(sheet[(y + 1) * sheetWide + 9], iris, 12))
                return y;
        }
        return isMale ? 11 : 12;
    }

    /// <summary>The head and the shoulders, with one more row of cheeks so that a mouth fits.</summary>
    private static Color[] Cut(Color[] sheet, int sheetWide, int top, int up)
    {
        var small = new Color[Small * Small];
        for (int y = 0; y < Small; y++)
        {
            int from = y + up;
            from = top + (from <= 12 ? from : from - 1);
            Array.Copy(sheet, from * sheetWide, small, y * Small, Small);
        }
        return small;
    }

    private static Color? Reddest(Color[] small, int from)
    {
        Color? best = null;
        int most = 60;
        for (int i = from * Small; i < Math.Min(small.Length, (from + 3) * Small); i++)
        {
            int red = small[i].A < 200 ? 0 : small[i].R - (small[i].G + small[i].B) / 2;
            if (red > most)
                (most, best) = (red, small[i]);
        }
        return best;
    }

    /// <summary>Lays over the painted face what they wear. The eyes are seen through the glasses.</summary>
    private static void PutOn(Color[] face, Color[] worn, Wear wear, int eye)
    {
        for (int i = 0; i < worn.Length; i++)
        {
            Color c = worn[i];
            if (c.A == 0)
                continue;
            int x = i % Cell, y = i / Cell;
            // the shadow of the glasses would hide the mouth
            if (wear == Wear.Glasses && y >= eye + 8 && Math.Max(c.R, Math.Max(c.G, c.B)) >= 90)
                continue;
            bool isLens = wear == Wear.Glasses && y >= eye && y < eye + 8 && (x is >= 20 and < 28 || x is >= 36 and < 44);
            float much = !isLens ? 1f : Math.Max(c.R, Math.Max(c.G, c.B)) < 70 ? 0.86f : 0.34f;
            face[i] = face[i].A == 0 ? c : Color.Lerp(face[i], c, much);
            face[i].A = 255;
        }
    }

    /// <summary>Takes the two pixels of an eye away, with its lashes.</summary>
    private static void Shut(Color[] small, int row, int x, Color skin)
    {
        for (int i = x; i < x + 2; i++)
        {
            small[row * Small + i] = small[(row + 1) * Small + i] = skin;
            Color lash = small[(row - 1) * Small + i];
            if (Math.Max(lash.R, Math.Max(lash.G, lash.B)) < 30)
                small[(row - 1) * Small + i] = skin;
        }
    }

    /// <summary>Twice as big, with the corners of each shape cut (the old Scale2x).</summary>
    private static Color[] Double(Color[] from, int side)
    {
        var to = new Color[side * side * 4];
        Color At(int x, int y) => from[Math.Clamp(y, 0, side - 1) * side + Math.Clamp(x, 0, side - 1)];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            Color p = At(x, y), a = At(x, y - 1), b = At(x + 1, y), c = At(x - 1, y), d = At(x, y + 1);
            int i = y * 2 * side * 2 + x * 2;
            to[i] = c == a && c != d && a != b ? a : p;
            to[i + 1] = a == b && a != c && b != d ? b : p;
            to[i + side * 2] = d == c && d != b && c != a ? c : p;
            to[i + side * 2 + 1] = b == d && b != a && d != c ? d : p;
        }
        return to;
    }

    /// <summary>The line around the face was one whole pixel of the small drawing: half of it becomes shade.</summary>
    private static void Soften(Color[] big, Color skin, Color shade, Color rim)
    {
        if (rim.A == 0)
            return;
        var old = (Color[])big.Clone();
        for (int y = 0; y < Cell; y++)
        for (int x = 0; x < Cell; x++)
        {
            if (old[y * Cell + x] != rim)
                continue;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                if (Math.Abs(dx) + Math.Abs(dy) <= 2 && x + dx is >= 0 and < Cell && y + dy is >= 0 and < Cell && old[(y + dy) * Cell + x + dx] == skin)
                    big[y * Cell + x] = shade;
            }
        }
    }

    private readonly struct Brush
    {
        private readonly Color[] _face, _under;
        private readonly Color _skin, _shade, _iris, _brow, _line, _lips;
        private readonly bool _isMale;

        internal Brush(Color[] face, Color[] under, Color skin, Color shade, Color iris, Color brow, Color? lipstick, bool isMale)
        {
            (_face, _under, _skin, _shade, _iris, _brow) = (face, under, skin, shade, iris, brow);
            _line = Color.Lerp(shade, new Color(30, 10, 20), 0.55f);
            _lips = lipstick ?? Color.Lerp(skin, new Color(150, 40, 50), isMale ? 0.6f : 0.75f);
            _isMale = isMale;
        }

        /// <summary>One dot, but never on the hair that falls over the face.</summary>
        private void Dot(int x, int y, Color color, float much = 1f, bool isOver = false)
        {
            int i = y * Cell + x;
            if (x is < 0 or >= Cell || y is < 0 or >= Cell || !isOver && !(Same(_under[i], _skin, 130) || Same(_under[i], _shade, 60)))
                return;
            _face[i] = Color.Lerp(_face[i], color, much);
            _face[i].A = 255;
        }

        private void Row(int from, int to, int y, Color color, float much = 1f, bool isOver = false)
        {
            for (int x = from; x < to; x++)
                Dot(x, y, color, much, isOver);
        }

        internal void Eye(Mood mood, int x0, bool isRight, int top)
        {
            int X(int i) => isRight ? x0 + 7 - i : x0 + i;        // 0 is the outer end and 7 the one by the nose
            Color dark = Color.Lerp(_iris, new Color(10, 20, 24), 0.55f), light = Color.Lerp(_iris, Color.White, 0.35f);
            if (mood == Mood.Tender)
            {
                for (int i = 0; i < 8; i++)
                {
                    Dot(X(i), top + ClosedEye[i] + 1, _line);
                    Dot(X(i), top + ClosedEye[i] + 2, _line, 0.35f);
                }
            }
            else
            {
                int tall = mood == Mood.Surprised ? 8 : 7;
                for (int i = _isMale ? 1 : 0; i < 8; i++)
                {
                    Dot(X(i), top - (i == 0 ? 0 : 1), _line);
                    if (i < 7)
                        Dot(X(i), top, _line, 0.8f);
                }
                for (int y = 1; y < tall; y++)
                {
                    for (int i = 1; i < 8; i++)
                        Dot(X(i), top + y, y > 1 ? new Color(255, 250, 244) : new Color(214, 204, 206));
                    for (int i = 3; i < 7; i++)
                        Dot(X(i), top + y, y < 3 ? dark : y < tall - 2 ? _iris : light);
                    if (y is >= 2 and < 5)
                    {
                        Dot(X(4), top + y, new Color(24, 16, 22));
                        Dot(X(5), top + y, new Color(24, 16, 22));
                    }
                }
                int spark = isRight ? X(5) : X(4);
                Dot(spark - 1, top + 1, Color.White);
                Dot(spark - 1, top + 2, Color.White);
                Dot(spark, top + 1, Color.White);
                for (int i = 2; i < 7; i++)
                    Dot(X(i), top + tall, _shade, 0.8f);
                if (mood == Mood.Serious)
                {
                    for (int i = 1; i < 8; i++)
                        Dot(X(i), top + 1, _line, 0.75f);
                }
            }

            int[] arch = Brows[(int)mood];
            for (int i = 0; i < arch.Length; i++)
            {
                Dot(X(i + 1), top - 5 + arch[i], _brow);
                Dot(X(i + 1), top - 4 + arch[i], _brow, 0.75f);
            }
            var blush = new Color(236, 92, 96);
            if (mood is Mood.Happy or Mood.Tender)
            {
                for (int y = 9; y < 12; y++)
                for (int i = -1; i < 4; i++)
                    Dot(X(i), top + y, blush, i is >= 0 and < 3 ? 0.38f : 0.2f);
            }
            else
            {
                for (int i = 0; i < 3; i++)
                    Dot(X(i), top + 10, blush, 0.22f);
            }
        }

        /// <param name="isOver">With a beard, the mouth is painted again on top of it.</param>
        internal void NoseAndMouth(Mood mood, int top, bool isOver)
        {
            if (!isOver)
            {
                Row(31, 33, top + 8, _shade, 0.6f);
                Dot(32, top + 7, _shade, 0.35f);
            }
            int y = top + 12;
            switch (mood)
            {
                case Mood.Happy:
                    Row(27, 37, y - 1, Color.Lerp(_lips, new Color(60, 10, 24), 0.5f), 1f, isOver);
                    Row(28, 36, y, new Color(255, 250, 246), 1f, isOver);
                    Row(28, 36, y + 1, new Color(150, 38, 48), 1f, isOver);
                    Row(29, 35, y + 2, new Color(214, 92, 98), 1f, isOver);
                    Dot(26, y - 2, _lips, 0.8f, isOver);
                    Dot(37, y - 2, _lips, 0.8f, isOver);
                    break;
                case Mood.Surprised:
                    for (int i = -1; i < 3; i++)
                        Row(30, 34, y + i, new Color(120, 30, 42), 1f, isOver);
                    Row(31, 33, y - 2, _lips, 1f, isOver);
                    Row(31, 33, y + 3, _lips, 1f, isOver);
                    break;
                default:
                    Row(29, 35, y, _lips, 1f, isOver);
                    int end = mood == Mood.Sad ? 1 : mood == Mood.Serious ? 0 : -1;
                    if (end != 0)
                    {
                        Dot(28, y + end, _lips, 0.85f, isOver);
                        Dot(35, y + end, _lips, 0.85f, isOver);
                    }
                    if (mood == Mood.Tender)
                    {
                        Dot(27, y - 2, _lips, 0.7f, isOver);
                        Dot(36, y - 2, _lips, 0.7f, isOver);
                    }
                    break;
            }
        }
    }
}
