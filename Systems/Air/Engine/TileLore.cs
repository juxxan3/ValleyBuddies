using System;
using System.Collections.Generic;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>What the drawing of a tile says about the ground.</summary>
internal enum Lay : byte
{
    None,

    /// <summary>The front of a cliff: the ground climbs one tile.</summary>
    Face,

    /// <summary>Steps: the ground climbs too, when what is around says so.</summary>
    Stair,

    /// <summary>The grass at the top of a cliff: the ground falls away through its transparent sides.</summary>
    Edge,

    /// <summary>The top of a thick forest.</summary>
    Canopy,

    /// <summary>Water that falls: it climbs like a cliff.</summary>
    Falls,

    /// <summary>It always lies on the ground, wherever it was put.</summary>
    Flat
}

/// <summary>
/// The outdoor sheets of the game, read by eye once and for all: which of their tiles are rock, steps, edges or forest. The four
/// seasons and every recolor keep the same places. Other sheets often have copies of those tiles, so they are known by their dots.
/// </summary>
internal static class TileLore
{
    private sealed class Sheet
    {
        public readonly Lay[] Kinds;

        public Sheet(int count, string faces, string stairs = "", string edges = "", string canopy = "", string falls = "", Lay rest = Lay.None)
        {
            Kinds = new Lay[count];
            Array.Fill(Kinds, rest);
            Set(canopy, Lay.Canopy);
            Set(edges, Lay.Edge);
            Set(stairs, Lay.Stair);
            Set(faces, Lay.Face);
            Set(falls, Lay.Falls);
        }

        private void Set(string numbers, Lay kind)
        {
            foreach (string part in numbers.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int dash = part.IndexOf('-');
                int from = int.Parse(dash < 0 ? part : part[..dash]), to = dash < 0 ? from : int.Parse(part[(dash + 1)..]);
                for (int k = from; k <= to && k < Kinds.Length; k++)
                    Kinds[k] = kind;
            }
        }
    }

    private static readonly Sheet Outdoors = new(1975,
        faces: "290 295-296 299 315 320-321 324 340 345-346 349 365 367-368 370-374 392-393 396 398-399 417-418 425-427 429 442-443 445-448 450-451 454 464-470 475-476 479 489-498 500-501 514-523 525-526 533 535 539-548 550-551 575-576 600-602 646 649 696 721 747-749 772 774 797 799 822-823 847 872 897 922",
        stairs: "347 397 452-453 477-478 502-503 527 552 577 647-648 671-674 697-699 722-724 773 798",
        edges: "291 294 297 316 319 341 344 364 366 369 389-391 394 412-416 419 437-441 444",
        canopy: "940-946 965-971 990-996 1015-1020 1040-1045 1065-1070");

    private static readonly Sheet Outdoors2 = new(800,
        faces: "0-3 6-7 16-18 22-23 32-34 38-39 48-55 64 66-71 80 82 96 98 372 375-376 380-381 384-388 391-397 400-403 405-407 409-413 417-418 420 433-434 436-437 448-454 464-467 480-483 487 496-499 502-503 517-519 544-551 560-567 576-583 592-599 608-615 624-631 640-647 656-663 676-677 688-695 704-711 724-725",
        edges: "368 371 373-374 389-390 404 421 438 455 471 486 501 516");

    private static readonly Sheet Waterfalls = new(1296, faces: "",
        falls: "37-38 73-74 181-184 217-220 253-256 289-292 433-436 469-472 505-508 541-544 685-688 721-724 757-760 793-796", rest: Lay.Flat);

    private static readonly Sheet Desert = new(512,
        faces: "6 11-12 15 22 24-25 27-28 31 38 41 43-44 47 54 56-57 59-63 72-73 76 78-79 88-89 104-105 117-122 133-138 149-154 165-170 221-223 237-239 253-255 269-271",
        edges: "7 10 13 23 26 39 42 53 55 58 69-71 74 84-87 90 99-101 103 106");

    private static readonly Sheet Island = new(2048,
        faces: "411-415 442-447 474-479 506-511 538-543 570-575 602-607 634-638 662-664 666-669 694-696 698-701 726-728 730-735 758-760 762-767 1042-1055 1074-1087 1106-1119 1138-1151 1170-1183",
        canopy: "19-23 25-28 45-60 77-87 109-120 141-153 177-184 209-216 242-246");

    private static readonly Sheet Beach = new(527, faces: "", canopy: "29-33 46-49 64-65");

    /// <summary>The tiles of the known sheets by their dots.</summary>
    private static readonly Dictionary<ulong, Lay> ByDots = new();

    /// <summary>The numbers of a sheet of the game; null for the sheets nobody has read.</summary>
    /// <param name="cols">How many tiles its rows have on the map that uses it.</param>
    private static Sheet? Of(string source, int cols)
    {
        int slash = source.LastIndexOfAny(new[] { '/', '\\' });
        string name = source[(slash + 1)..];
        bool Ends(string end) => name.EndsWith(end, StringComparison.OrdinalIgnoreCase);
        if (Ends("_outdoorsTileSheet") && cols == 25)
            return Outdoors;
        if (Ends("_outdoorsTileSheet2") && cols == 16)
            return Outdoors2;
        if (Ends("_Waterfalls") && cols == 36)
            return Waterfalls;
        if (Ends("_beach") && cols == 17)
            return Beach;
        if (name.Equals("DesertTiles", StringComparison.OrdinalIgnoreCase) && cols == 16)
            return Desert;
        if (name.Equals("island_tilesheet_1", StringComparison.OrdinalIgnoreCase) && cols == 32)
            return Island;
        return null;
    }

    /// <summary>What a tile is. Those of the known sheets are remembered, so their copies in other sheets are known too.</summary>
    /// <param name="dots">Its 256 dots.</param>
    public static Lay Kind(string source, int cols, int index, uint[] dots)
    {
        ulong print = Print(dots);
        if (print == 0ul)
            return Lay.None;
        lock (ByDots)
        {
            if (Of(source, cols) is { } sheet)
                return ByDots[print] = index < sheet.Kinds.Length ? sheet.Kinds[index] : Lay.None;
            return ByDots.TryGetValue(print, out Lay known) ? known : Lay.None;
        }
    }

    /// <summary>Learns a whole sheet at once, before reading maps that may have copies of it.</summary>
    /// <param name="art">All its dots.</param>
    public static void Learn(string source, uint[] art, int wide)
    {
        int cols = wide / 16, rows = art.Length / Math.Max(1, wide) / 16;
        if (Of(source, cols) is not { } sheet)
            return;
        var dots = new uint[256];
        for (int k = 0; k < Math.Min(sheet.Kinds.Length, cols * rows); k++)
        {
            if (sheet.Kinds[k] == Lay.None)
                continue;
            for (int y = 0; y < 16; y++)
                Array.Copy(art, (k / cols * 16 + y) * wide + k % cols * 16, dots, y * 16, 16);
            ulong print = Print(dots);
            if (print == 0ul)
                continue;
            lock (ByDots)
                ByDots[print] = sheet.Kinds[k];
        }
    }

    public static void Forget()
    {
        lock (ByDots)
            ByDots.Clear();
    }

    /// <summary>A number that says how the dots of a tile are. Transparent dots are all alike, and a tile with almost nothing drawn is a zero.</summary>
    private static ulong Print(uint[] dots)
    {
        ulong hash = 14695981039346656037ul;
        int drawn = 0;
        foreach (uint c in dots)
        {
            bool there = c >> 24 >= 128;
            drawn += there ? 1 : 0;
            hash ^= there ? c : 0u;
            hash *= 1099511628211ul;
        }
        return drawn < 24 ? 0ul : hash;
    }
}
