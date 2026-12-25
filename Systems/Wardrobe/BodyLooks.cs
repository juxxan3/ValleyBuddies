using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using StardewModdingAPI;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// Where the clothes of a villager begin and end in their 16 x 32 pictures: first row of the clothes, waist, shoes and
/// eyes, and whether their hair falls over the clothes.
/// </summary>
internal readonly record struct BodySize(int Neck, int Waist, int Ankle, int Eyes, bool LongHair);

/// <summary>
/// The measurements of every villager of the game, taken by eye, and a tape measure for everybody else: somebody drawn by
/// another mod is measured by how much their figure looks like the ones already known, row by row.
/// </summary>
internal static class BodyLooks
{
    private const int Rows = 32, Marks = 8, Neighbours = 5;

    /// <summary>How much each mark counts: widths, skin, hands, hair, change of colour.</summary>
    private static readonly float[] Weights = { .7f, 1f, .5f, 1.6f, 1.2f, .9f, .6f, .4f };

    private sealed record Known(string Name, BodySize Size, bool Teaches, HashSet<int> Others, Dictionary<int, BodyPose> Told, float[] Profile);

    private static readonly List<Known> Bodies = new();

    /// <summary>The pictures where one of the game's villagers wears something else on purpose; nothing for who is not one of them.</summary>
    internal static HashSet<int>? OtherClothes(string who) => Bodies.Find(b => b.Name == who)?.Others;

    /// <summary>The pictures whose head looks like none of the walking ones, and how it stands.</summary>
    internal static BodyPose? Told(string who, int frame) => Bodies.Find(b => b.Name == who)?.Told is { } told && told.TryGetValue(frame, out BodyPose pose) ? pose : null;

    internal static void Load(IModHelper helper, IMonitor monitor)
    {
        Bodies.Clear();
        string path = Path.Combine(helper.DirectoryPath, "assets", "wardrobe", "bodies.txt");
        if (!File.Exists(path))
        {
            monitor.Log("assets/wardrobe/bodies.txt is missing: companions cannot be dressed.", LogLevel.Warn);
            return;
        }

        foreach (string line in File.ReadAllLines(path))
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 10 || line[0] == '#' || parts[9].Length != Rows * Marks)
                continue;
            float[] profile = new float[Rows * Marks];
            for (int i = 0; i < profile.Length; i++)
                profile[i] = (parts[9][i] <= '9' ? parts[9][i] - '0' : parts[9][i] - 'a' + 10) * Weights[i % Marks];
            Bodies.Add(new Known(parts[0], new BodySize(int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]), int.Parse(parts[4]), parts[5] == "1"),
                parts[6] == "1", ReadOthers(parts[7]), ReadTold(parts[8]), profile));
        }
    }

    /// <summary>"28-34,51": pictures one by one or from one to another.</summary>
    private static HashSet<int> ReadOthers(string text)
    {
        var frames = new HashSet<int>();
        if (text == "-")
            return frames;
        foreach (string part in text.Split(','))
        {
            string[] ends = part.Split('-');
            for (int frame = int.Parse(ends[0]); frame <= int.Parse(ends[^1]); frame++)
                frames.Add(frame);
        }

        return frames;
    }

    /// <summary>"27:0,0,-3": picture, side, and how far the head moved.</summary>
    private static Dictionary<int, BodyPose> ReadTold(string text)
    {
        var told = new Dictionary<int, BodyPose>();
        if (text == "-")
            return told;
        foreach (string part in text.Split(';'))
        {
            string[] halves = part.Split(':'), pose = halves[1].Split(',');
            told[int.Parse(halves[0])] = new BodyPose(int.Parse(pose[0]), int.Parse(pose[1]), int.Parse(pose[2]), true);
        }

        return told;
    }

    internal static bool IsReady => Bodies.Count > 0;

    /// <summary>
    /// Takes the measurements of a sheet. <paramref name="isKnown"/> tells whether it is really the villager of the game
    /// drawn there, and not a figure that another mod drew under the same name.
    /// </summary>
    internal static BodySize? Measure(string who, Color[] sheet, int width, int height, out bool isKnown)
    {
        isKnown = false;
        float[]? profile = Profile(sheet, width, height);
        Known? own = Bodies.Find(b => b.Name == who);
        if (profile == null)
        {
            isKnown = own != null;
            return own?.Size;
        }

        if (own != null && Distance(profile, own.Profile, out int moved) < 9f && moved == 0)
        {
            isKnown = true;
            return own.Size;
        }

        // the five figures that look most like this one, each with a vote that weighs more the closer it is
        var near = new List<(float Far, int Moved, BodySize Size)>();
        foreach (Known body in Bodies)
        {
            if (body.Teaches)
                near.Add((Distance(profile, body.Profile, out int by), by, body.Size));
        }

        if (near.Count == 0)
            return null;
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        if (near.Count > Neighbours)
            near.RemoveRange(Neighbours, near.Count - Neighbours);
        return new BodySize(Middle(near, s => s.Neck), Middle(near, s => s.Waist), Math.Min(31, Middle(near, s => s.Ankle)), Middle(near, s => s.Eyes), true);
    }

    /// <summary>The weighted median of one measurement among the closest figures.</summary>
    private static int Middle(List<(float Far, int Moved, BodySize Size)> near, Func<BodySize, int> read)
    {
        var votes = new List<(int Row, float Weight)>();
        float half = 0;
        foreach (var (far, moved, size) in near)
        {
            float weight = 1f / ((.5f + far) * (.5f + far));
            votes.Add((read(size) + moved, weight));
            half += weight / 2f;
        }

        votes.Sort((a, b) => a.Row.CompareTo(b.Row));
        float sum = 0;
        foreach (var (row, weight) in votes)
        {
            sum += weight;
            if (sum >= half)
                return row;
        }

        return votes[^1].Row;
    }

    private static float Distance(float[] a, float[] b, out int moved)
    {
        float best = float.MaxValue;
        moved = 0;
        for (int by = -2; by <= 2; by++)
        {
            int rows = Rows - Math.Abs(by);
            float sum = 0;
            for (int y = 3; y < Math.Min(30, rows); y++)
            {
                int ya = y + Math.Max(0, by), yb = y + Math.Max(0, -by);
                for (int m = 0; m < Marks; m++)
                    sum += Math.Abs(a[ya * Marks + m] - b[yb * Marks + m]);
            }

            float far = sum / rows + Math.Abs(by) * 1.2f;
            if (far < best)
            {
                best = far;
                moved = by;
            }
        }

        return best;
    }

    /// <summary>The figure of a sheet, row by row, seen from the front, the side and behind.</summary>
    private static float[]? Profile(Color[] sheet, int width, int height)
    {
        if (width < 16 || height < 96)
            return null;
        Color At(int side, int x, int y) => sheet[(side * 32 + y) * width + x];   // 0 front, 1 right, 2 behind

        int top = -1;
        for (int y = 0; y < Rows && top < 0; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                if (At(0, x, y).A > 0)
                    top = y;
            }
        }

        if (top < 0)
            return null;

        var hair = new Dictionary<uint, int>();
        for (int y = top; y < Math.Min(Rows, top + 9); y++)
        {
            for (int x = 0; x < 16; x++)
            {
                if (At(2, x, y).A > 0)
                    BodyTones.Add(hair, At(2, x, y).PackedValue);
            }
        }

        var face = new Dictionary<uint, int>();
        uint common = 0;
        int most = 0;
        for (int y = top + 4; y < Math.Min(30, top + 15); y++)
        {
            for (int x = 4; x < 12; x++)
            {
                Color c = At(0, x, y);
                if (c.A == 0 || !BodyTones.IsWarm(c) || hair.GetValueOrDefault(c.PackedValue) >= 6)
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
            return null;
        Vector3 skin = BodyTones.Hsv(new Color { PackedValue = common });
        bool IsSkin(Color c) => c.A > 0 && BodyTones.IsAlike(BodyTones.Hsv(c), skin) && hair.GetValueOrDefault(c.PackedValue) < 6;

        float[] profile = new float[Rows * Marks];
        for (int y = 0; y < Rows; y++)
        {
            int front = 0, side = 0, back = 0, middle = 0, beside = 0, hands = 0, locks = 0, change = 0;
            for (int x = 0; x < 16; x++)
            {
                Color a = At(0, x, y), b = At(1, x, y);
                front += a.A > 0 ? 1 : 0;
                side += b.A > 0 ? 1 : 0;
                back += At(2, x, y).A > 0 ? 1 : 0;
                if (IsSkin(a))
                {
                    middle += x is >= 4 and < 12 ? 1 : 0;
                    hands += x is >= 1 and <= 4 or >= 11 and <= 14 ? 1 : 0;
                }

                beside += IsSkin(b) ? 1 : 0;
                locks += b.A > 0 && hair.ContainsKey(b.PackedValue) ? 1 : 0;
                if (y > 0 && x is >= 5 and < 11)
                {
                    Color above = At(0, x, y - 1);
                    change += Math.Abs(a.R - above.R) + Math.Abs(a.G - above.G) + Math.Abs(a.B - above.B);
                }
            }

            int i = y * Marks;
            profile[i] = front * Weights[0];
            profile[i + 1] = side * Weights[1];
            profile[i + 2] = back * Weights[2];
            profile[i + 3] = middle * Weights[3];
            profile[i + 4] = beside * Weights[4];
            profile[i + 5] = hands * Weights[5];
            profile[i + 6] = locks * Weights[6];
            profile[i + 7] = Math.Min(35, (int)Math.Round(change / 150f)) * Weights[7];
        }

        return profile;
    }
}

/// <summary>Small questions about a colour: how light it is, and whether it could be somebody's skin.</summary>
internal static class BodyTones
{
    /// <summary>How light a colour looks, 0-255.</summary>
    internal static float Light(Color c) => c.R * .299f + c.G * .587f + c.B * .114f;

    /// <summary>Hue, saturation and value, each 0-1.</summary>
    internal static Vector3 Hsv(Color c)
    {
        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
        float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), span = max - min;
        if (span <= 0f)
            return new Vector3(0f, 0f, max);
        float hue = max == r ? (g - b) / span / 6f : max == g ? (2f + (b - r) / span) / 6f : (4f + (r - g) / span) / 6f;
        return new Vector3(hue < 0f ? hue + 1f : hue, span / max, max);
    }

    internal static bool IsWarm(Color c)
    {
        Vector3 v = Hsv(c);
        return (v.X < .13f || v.X > .94f) && v.Z > .33f && v.Y is > .10f and < .85f;
    }

    /// <summary>Whether a colour is the same skin in another light.</summary>
    internal static bool IsAlike(Vector3 tone, Vector3 skin)
    {
        float hue = Math.Abs(tone.X - skin.X);
        return Math.Min(hue, 1f - hue) < .055f && tone.Z > skin.Z * .70f && tone.Y < skin.Y + .28f;
    }

    internal static int Add(Dictionary<uint, int> counts, uint tone)
        => counts[tone] = counts.GetValueOrDefault(tone) + 1;
}
