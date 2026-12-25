using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// The figure that twelve stars draw in the sky of each neighbor: the sword of one, the guitar of another. Whoever has none
/// of their own (somebody of another mod, a grown child) always gets the same one of the five that are kept for them.
/// </summary>
internal sealed class SkyFigure
{
    /// <summary>Stars of a whole constellation.</summary>
    internal const int Full = 12;

    /// <summary>The paper the figures are drawn on.</summary>
    internal const float Wide = 32f, Tall = 22f;

    internal string Key { get; }

    /// <summary>The color of the figure once it is complete.</summary>
    internal Color Glow { get; }

    /// <summary>The twelve stars, in the order they are born.</summary>
    internal Vector2[] Stars { get; }

    /// <summary>Lines from star to star. One that comes back to its first star is a shape that can be filled.</summary>
    internal int[][] Strokes { get; }

    /// <summary>Every piece of line once: from a star to the next.</summary>
    internal (int From, int To)[] Lines { get; }

    private SkyFigure(string key, string glow, string stars, string strokes)
    {
        Key = key;
        uint rgb = uint.Parse(glow, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        Glow = new Color((int)(rgb >> 16 & 255), (int)(rgb >> 8 & 255), (int)(rgb & 255));

        string[] points = stars.Split(' ');
        Stars = new Vector2[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            string[] xy = points[i].Split(',');
            Stars[i] = new Vector2(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture));
        }

        string[] paths = strokes.Split(' ');
        Strokes = new int[paths.Length][];
        var lines = new List<(int, int)>();
        var known = new HashSet<int>();
        for (int i = 0; i < paths.Length; i++)
        {
            Strokes[i] = Array.ConvertAll(paths[i].Split('-'), int.Parse);
            for (int k = 1; k < Strokes[i].Length; k++)
            {
                int a = Strokes[i][k - 1], z = Strokes[i][k];
                if (known.Add(Math.Min(a, z) * 100 + Math.Max(a, z)))
                    lines.Add((a, z));
            }
        }
        Lines = lines.ToArray();
    }

    // ------------------------------------------------------------------ who has which
    internal static SkyFigure Of(string who)
    {
        if (Owners.TryGetValue(who, out string? key))
            return ByKey[key];
        int dice = 17;
        foreach (char letter in who)
            dice = unchecked(dice * 31 + letter);
        return ByKey[Spare[(dice & int.MaxValue) % Spare.Length]];
    }

    /// <summary>The neighbor a figure belongs to; nobody, for the five that are kept for the others.</summary>
    internal static string? OwnerOf(string key)
    {
        foreach (var pair in Owners)
        {
            if (pair.Value == key)
                return pair.Key;
        }
        return null;
    }

    /// <summary>All of them, for the pictures that hang on a wall.</summary>
    internal static IReadOnlyList<SkyFigure> All => Drawn;

    internal static bool TryGet(string key, out SkyFigure figure) => ByKey.TryGetValue(key, out figure!);

    private static readonly string[] Spare = { "heart", "star", "cat", "crown", "key" };

    private static readonly Dictionary<string, string> Owners = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Abigail"] = "sword", ["Alex"] = "gridball", ["Elliott"] = "quill", ["Emily"] = "bird", ["Haley"] = "camera", ["Harvey"] = "plane",
        ["Leah"] = "leaf", ["Maru"] = "telescope", ["Penny"] = "book", ["Sam"] = "guitar", ["Sebastian"] = "frog", ["Shane"] = "chicken",
        ["Krobus"] = "lantern", ["Caroline"] = "teacup", ["Clint"] = "anvil", ["Demetrius"] = "flask", ["Evelyn"] = "tulip", ["George"] = "television",
        ["Gus"] = "mug", ["Jas"] = "butterfly", ["Jodi"] = "pot", ["Kent"] = "medal", ["Lewis"] = "hat", ["Linus"] = "tent",
        ["Marnie"] = "cow", ["Pam"] = "bus", ["Pierre"] = "carrot", ["Robin"] = "house", ["Sandy"] = "cactus", ["Vincent"] = "boat",
        ["Willy"] = "fish", ["Wizard"] = "wizardhat", ["Dwarf"] = "pickaxe", ["Leo"] = "turtle"
    };

    private static readonly SkyFigure[] Drawn =
    {
        new("sword", "B69CFF", "16,0 13.5,3.5 13.5,12.5 8.5,13.5 14.4,15.2 14.4,20 17.6,20 17.6,15.2 23.5,13.5 18.5,12.5 18.5,3.5 16,8", "0-1-2-3-4-5-6-7-8-9-10-0 0-11"),
        new("gridball", "E8A070", "2,11 7,5 16,2.6 25,5 30,11 25,17 16,19.4 7,17 11,11 21,11 14,9 18,13", "0-1-2-3-4-5-6-7-0 8-9 8-10 9-11"),
        new("quill", "9FD0FF", "3,21.5 8.5,15.5 9.5,9.5 14,4.5 21,1 29.5,0 27.5,7 22.5,12 16,15.5 19,7.5 13.5,11.5 9,21.5", "1-2-3-4-5-6-7-8-1 0-1-10-9-5 0-11"),
        new("bird", "6FE0D8", "1.5,9.5 6,5.5 10.5,8 12.5,0 20.5,3 19.5,9 30,10 27.5,16 20,14.5 13,17.5 6.5,13.5 6.5,8.6", "0-1-2-3-4-5-6-7-8-9-10-0 11"),
        new("camera", "FFE08A", "3,6.5 3,19.5 29,19.5 29,6.5 21.5,6.5 19.5,3 12.5,3 10.5,6.5 16,8.4 20.6,13 16,17.6 11.4,13", "0-1-2-3-4-5-6-7-0 8-9-10-11-8"),
        new("plane", "9CC8FF", "16,0 14,6 1,13.5 14,12.6 14.8,17.4 9.5,21.5 16,20 22.5,21.5 17.2,17.4 18,12.6 31,13.5 18,6", "0-1-2-3-4-5-6-7-8-9-10-11-0"),
        new("leaf", "F0A860", "16,22 16,16.6 6.6,17.6 9.8,13 2,8 10,7.6 16,0.2 22,7.6 30,8 22.2,13 25.4,17.6 16,10", "1-2-3-4-5-6-7-8-9-10-1 0-1-11-6 4-11-8"),
        new("telescope", "D49CFF", "2,12.6 4,16.4 28,6.8 24.8,0.4 14.6,12.6 7,22 14.6,22 22.2,22 9,9.6 11,13.8 17.4,5 20.4,10", "0-1-2-3-0 4-5 4-6 4-7 8-9 10-11"),
        new("book", "F6DDB0", "16,6.4 10,3.4 2,5 2,18 10,16.6 16,20 22,16.6 30,18 30,5 22,3.4 6,9.6 11.5,10.2", "0-1-2-3-4-5-0 0-9-8-7-6-5-0 10-11"),
        new("guitar", "FFC070", "13.6,0.4 18.4,0.4 16,3 16,8.4 11.4,9.6 12.8,13 8,17.2 12.6,21.8 19.4,21.8 24,17.2 19.2,13 20.6,9.6", "3-4-5-6-7-8-9-10-11-3 0-2-1 2-3"),
        new("frog", "8CE88C", "2.4,12 4.6,6 9.4,2.6 16,6.4 22.6,2.6 27.4,6 29.6,12 24,19 8,19 9.4,7.4 22.6,7.4 16,14.4", "0-1-2-3-4-5-6-7-8-0 0-11-6 9 10"),
        new("chicken", "FFE6C0", "1.6,8.6 6,2 10.4,6.4 16,10.6 27,2.6 26.4,13 20,18.4 12,18.4 6,13.6 12.4,22.4 20,22.4 17.4,14.4", "0-1-2-3-4-5-6-7-8-0 7-9 6-10 3-11-5"),
        new("lantern", "FFD070", "16,0 10,5 22,5 7.6,8.4 7.6,17.4 24.4,17.4 24.4,8.4 11,21.6 21,21.6 16,9.4 13.4,14.6 18.6,14.6", "1-3-4-5-6-2-1 1-0-2 4-7-8-5 9-10-11-9"),
        new("teacup", "F6B8D0", "3.6,8 23,8 21.4,14.6 18,18.4 8.6,18.4 5.2,14.6 28.4,9 28,13.8 1.6,21.4 25,21.4 13.4,0.6 13.4,5", "0-1-2-3-4-5-0 1-6-7-2 8-9 10-11"),
        new("anvil", "A8B4D8", "1.6,6.4 28.6,6.4 22.4,10.8 18.8,11.4 18.8,15 23.6,20.6 8.6,20.6 13.4,15 13.4,11.4 8,10.4 12,1 20,2", "0-1-2-3-4-5-6-7-8-9-0 10 11"),
        new("flask", "90E8B8", "12.4,0.4 19.6,0.4 18.4,8 27.4,19 25,21.8 7,21.8 4.6,19 13.6,8 8.4,14.6 23.6,14.6 13.4,18.2 18,11.6", "0-1-2-3-4-5-6-7-0 8-9 10 11"),
        new("tulip", "FF98B8", "8.6,2 12.6,5.4 16,0.6 19.4,5.4 23.4,2 22,10 16,12.8 10,10 16,22.4 16,18.4 7.6,14.4 24.4,14.4", "0-1-2-3-4-5-6-7-0 6-9-8 10-9-11"),
        new("television", "9CD8E8", "3,6.4 29,6.4 29,20.6 3,20.6 6,9.4 21,9.4 21,17.6 6,17.6 10,0.2 16,6.4 22,0.2 25.2,11", "0-9-1-2-3-0 4-5-6-7-4 8-9-10 11"),
        new("mug", "F0C070", "6,6.8 22,6.8 21,21.4 7,21.4 28.4,9.2 28,15.8 6.4,3.4 11.4,0.8 16.8,1.6 21.6,3.6 10.6,11 11,17", "0-1-2-3-0 1-4-5-2 0-6-7-8-9-1 10-11"),
        new("butterfly", "F0A0F0", "16,8 16,18.4 9,1.4 2.4,4.6 5.4,12.4 8.4,20.4 23,1.4 29.6,4.6 26.6,12.4 23.6,20.4 13,2.6 19,2.6", "0-2-3-4-0 0-4-5-1-0 0-6-7-8-0 0-8-9-1-0 10-0-11"),
        new("pot", "FFB090", "5,8.4 27,8.4 25,20.8 7,20.8 1.4,11 30.6,11 8,5 24,5 16,1.6 13,12.6 19,12.6 16,17", "0-1-2-3-0 0-4 1-5 0-6-8-7-1 9-10-11-9"),
        new("medal", "FFD870", "10.4,0.2 21.6,0.2 16,7.4 22.6,11 22.6,17.6 16,21.6 9.4,17.6 9.4,11 16,10.6 18.8,16.4 13.2,16.4 16,14", "0-2-1 2-3-4-5-6-7-2 8-9-10-8 11"),
        new("hat", "C8A88C", "1.6,18 30.4,18 25.6,21.4 6.4,21.4 8.4,18 9.4,3.4 22.6,3.4 23.6,18 8.8,13 23.2,13 27,8.4 25.4,3.6", "0-4-7-1-2-3-0 4-8-5-6-9-7-4 8-9-10-11"),
        new("tent", "E8C878", "14.4,3.4 2.4,19 26.4,19 14.4,9.4 10,19 18.8,19 0.2,22 28.8,22 19.4,0.8 26,1 29.6,5 26,9", "0-1-4-5-2-0 3-4 3-5 1-6 2-7 0-8 9-10-11"),
        new("cow", "F0D8C8", "7,0.4 25,0.4 1.6,6.8 30.4,6.8 9,5 23,5 22.4,13 20,20.6 12,20.6 9.6,13 13.6,17 18.4,17", "4-5-6-7-8-9-4 0-4-2-9 1-5-3-6 10 11"),
        new("bus", "F0C858", "2,4 26,4 30,11 30,18 2,18 2,11 10,4 10,11 18,4 18,11 8,21 23.6,21", "0-6-8-1-2-3-4-5-0 5-7-9-2 6-7 8-9 10 11"),
        new("carrot", "F4E0A0", "7.6,9.4 16,6.6 24.4,9.4 21,15.4 16,22.4 11,15.4 8.6,1.4 16,0 23.4,1.4 4,5.6 28,5.6 17,12.6", "0-1-2-3-4-5-0 1-6-9 1-7 1-8-10 5-11"),
        new("house", "E8B080", "16,0.4 2,10.6 30,10.6 6,10.6 6,21.6 26,21.6 26,10.6 13,21.6 13,14.6 19,14.6 19,21.6 25.4,2.4", "0-1-3-4-7-10-5-6-2-0 7-8-9-10 3-6 11"),
        new("cactus", "90D888", "13,22 13,14 13,3 16,0.2 19,3 19,11.4 19,22 6.4,13.4 6.4,7.4 25.8,10.8 25.8,5 29.6,1", "0-1-2-3-4-5-6-0 1-7-8 5-9-10 11"),
        new("boat", "A8D8F8", "1.4,13.6 30.6,13.6 24,19.8 8,19.8 16,1 8.6,13.6 23.4,13.6 16,13.6 3.4,22 11.8,21.2 20.2,22 28.6,21.2", "0-5-7-6-1-2-3-0 4-5-7-6-4 4-7 8-9-10-11"),
        new("fish", "80C8F0", "1.6,11 7.6,5.8 15,4 21,7 24,11 21,15 15,18 7.6,16.2 30.4,4.6 30.4,17.4 7.6,9.6 14.6,11", "0-1-2-3-4-5-6-7-0 4-8-9-4 10 2-11-6"),
        new("wizardhat", "A890FF", "25,3.4 18,0.4 12,8 9,16 1.6,18.4 8,21.8 24,21.8 30.4,18.4 23.4,16 21,7 16.6,11 16.2,18", "0-1-2-3-4-5-6-7-8-9-0 3-11-8 10"),
        new("pickaxe", "B8C8D8", "2,10.4 7.6,4.4 16,1.4 24.4,4.4 30,10.4 23.6,8.6 18,6.6 18,22 14,22 14,6.6 8.4,8.6 25,17", "0-1-2-3-4-5-6-7-8-9-10-0 11"),
        new("turtle", "88D8A8", "5,14.6 7.4,7 15,2.8 22.4,6.6 25,14.6 30,8.6 31.4,13.4 8.4,20 21.4,20 1,16.8 12,9.4 18.8,9.4", "0-1-2-3-4-0 4-5-6-4 0-7 4-8 0-9 1-10-11-3"),
        new("heart", "FF90A8", "16,5.8 20.4,1.6 25.6,0.8 30,5 29.4,11 23.4,16.8 16,22 8.6,16.8 2.6,11 2,5 6.4,0.8 11.6,1.6", "0-1-2-3-4-5-6-7-8-9-10-11-0"),
        new("star", "FFE890", "16,0 19.4,7.6 28,8 21.4,13 24,21.4 16,16.8 8,21.4 10.6,13 4,8 12.6,7.6 28.6,1.4 3.4,18.6", "0-1-2-3-4-5-6-7-8-9-0 10 11"),
        new("cat", "E0B8F0", "4.6,0.6 11,5.6 21,5.6 27.4,0.6 29.4,13 23,20.4 9,20.4 2.6,13 10.8,11.6 21.2,11.6 16,15 16,17.6", "0-1-2-3-4-5-6-7-0 8 9 10-11"),
        new("crown", "FFD860", "4,20.6 28,20.6 30.4,6 22.4,12.4 16,3 9.6,12.4 1.6,6 5,16.6 27,16.6 16,16.6 16,0 10,18.6", "0-1-8-2-3-4-5-6-7-0 7-9-8 10-4 11"),
        new("key", "F0D890", "3,6 8.4,2.6 13.8,6 13.8,12 8.4,15.4 3,12 13.8,9 30,9 30,14.6 24.4,9 24.4,13.4 8.4,9", "0-1-2-6-3-4-5-0 6-9-7-8 9-10 11")
    };

    // last on purpose: it is filled from the two tables above
    private static readonly Dictionary<string, SkyFigure> ByKey = Index();

    private static Dictionary<string, SkyFigure> Index()
    {
        var index = new Dictionary<string, SkyFigure>(StringComparer.Ordinal);
        foreach (SkyFigure figure in Drawn)
            index[figure.Key] = figure;
        return index;
    }
}
