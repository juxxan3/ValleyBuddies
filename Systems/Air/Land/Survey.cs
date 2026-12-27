using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using xTile;
using xTile.Layers;
using xTile.Tiles;

namespace ValleyBuddies.Systems.Air.Land;

/// <summary>
/// Everything that has to be known about a place to build its island. The game can only be read from its own thread, so this is
/// done there, a little each time; from then on nobody needs the game to build it.
/// </summary>
internal sealed class Survey
{
    /// <summary>One tile of a sheet, as it is used on this map.</summary>
    internal sealed class Stamp
    {
        public uint[] Dots = Array.Empty<uint>();
        public int Sheet, Col, Row;
        public Lay Lay;

        /// <summary>The sides that are mostly transparent.</summary>
        public Relief.Drop Open;

        /// <summary>It is water; it covers its whole tile, or most of it; it is used somewhere as the ground; it is only a shadow; it is made of leaves.</summary>
        public bool Wet, Full, Solid, Floor, Faint, Leafy;

        /// <summary>It is nothing but darkness, what the maps are painted with where nobody gets to.</summary>
        public bool Void;

        /// <summary>Its drawing does not reach its bottom edge everywhere, as the feet of a fence or of a plant and not as a piece of a wall.</summary>
        public bool Ends;

        private uint[]? _shades;

        /// <summary>Whether its drawing goes on through that side.</summary>
        public bool Goes(Relief.Drop side) => (Open & side) == 0;

        /// <summary>How much of their colors two tiles have in common, from 0 to 1: each house of the game was painted with its own.</summary>
        public float Kin(Stamp other)
        {
            uint[] a = Shades(), b = other.Shades();
            int same = 0;
            for (int i = 0, j = 0; i < a.Length && j < b.Length;)
            {
                if (a[i] == b[j])
                    (same, i, j) = (same + 1, i + 1, j + 1);
                else if (a[i] < b[j])
                    i++;
                else
                    j++;
            }
            return same / (float)Math.Max(1, Math.Min(a.Length, b.Length));
        }

        private uint[] Shades()
        {
            if (_shades == null)
            {
                _shades = Dots.Where(static each => each >> 24 >= 128).Select(static each => each & 0xffffff).ToArray();
                Array.Sort(_shades);
            }
            return _shades;
        }
    }

    /// <param name="Order">The layer (0 ground, 1 buildings, 2 front, 3 always front) times a hundred, plus fifty, plus the number that it may have in its name.</param>
    internal readonly record struct Spot(Stamp Stamp, short X, short Y, short Order)
    {
        public int Layer => Order / 100;
    }

    public readonly string Name;
    public readonly int Cols, Rows;

    /// <summary>The map that was read, the season and whether the windows were lit: with any of them different, it has to be read again.</summary>
    public readonly Map Map;
    public readonly Season Season;
    public readonly bool Dark;

    public readonly List<Spot> Ground = new(), Above = new();
    public readonly bool[] Wet;
    public List<Sprout> Sprouts = new();
    public List<House> Houses = new();

    /// <summary>Lamps: where they are and how far they reach.</summary>
    public List<Vector3> Lamps = new();

    /// <summary>The waves of the game, their color, and a piece of its cliffs for the maps that do not have any.</summary>
    public uint[] Waves = Array.Empty<uint>(), Rock = Array.Empty<uint>();
    public Color Tide;

    /// <summary>Everything has been read.</summary>
    public bool Done { get; private set; }

    /// <summary>What went wrong, if anything did.</summary>
    public string? Fault { get; private set; }

    /// <summary>How long it took, in milliseconds, and the longest step.</summary>
    public double Took { get; private set; }
    public double Longest { get; private set; }

    private static readonly Dictionary<(Texture2D, int, int), uint[]> Shared = new();

    private readonly GameLocation _place;
    private readonly IEnumerator<bool> _steps;
    private readonly Dictionary<(TileSheet, int), Stamp?> _stamps = new();
    private readonly List<TileSheet> _sheets = new();
    private readonly Dictionary<TileSheet, (Dots.Sheet Summer, Dots.Sheet? Fall)> _years = new();
    private readonly Dictionary<Point, int>?[] _night = new Dictionary<Point, int>?[4];
    private long _mark;

    private Survey(GameLocation place, bool dark)
    {
        _place = place;
        Map = place.Map;
        Name = place.NameOrUniqueName;
        Season = place.GetSeason();
        Dark = dark;
        Layer first = Map.GetLayer("Back") ?? Map.Layers[0];
        (Cols, Rows) = (first.LayerWidth, first.LayerHeight);
        Wet = new bool[Cols * Rows];
        _steps = Read().GetEnumerator();
    }

    /// <summary>Starts to read a place; null when it has no map.</summary>
    /// <param name="dark">With the windows lit.</param>
    public static Survey? Of(GameLocation place, bool dark) => place.Map is { Layers.Count: > 0 } ? new Survey(place, dark) : null;

    /// <summary>Whether what was read is still what there is.</summary>
    public bool Holds(GameLocation place, bool dark) => ReferenceEquals(place.Map, Map) && place.GetSeason() == Season && dark == Dark;

    /// <summary>Reads for about that long. Returns whether it has finished.</summary>
    public bool Work(double milliseconds)
    {
        if (Done)
            return true;
        var clock = Stopwatch.StartNew();
        double last = 0.0;
        try
        {
            while (_steps.MoveNext())
            {
                double now = clock.Elapsed.TotalMilliseconds;
                Longest = Math.Max(Longest, now - last);
                last = now;
                if (now >= milliseconds)
                {
                    Took += now;
                    return false;
                }
            }
        }
        catch (Exception error)
        {
            Fault = $"{error.GetType().Name}: {error.Message}";
        }
        Longest = Math.Max(Longest, clock.Elapsed.TotalMilliseconds - last);
        Took += clock.Elapsed.TotalMilliseconds;
        _stamps.Clear();
        _years.Clear();
        Done = true;
        return true;
    }

    /// <summary>Reads again what changes from one day to the next: what grows, what somebody put and the lamps. Returns whether something is different.</summary>
    /// <remarks>The lists are new, so an island that is being built with the old ones does not notice.</remarks>
    public bool Renew()
    {
        ReadLiving();
        long now = MarkOf();
        bool changed = now != _mark;
        _mark = now;
        return changed;
    }

    private void ReadLiving()
    {
        Sprouts = Growth.Of(_place);
        Houses = Growth.Buildings(_place);
        Lamps = new List<Vector3>();
        ReadLamps();
    }

    /// <summary>A number for all that is not in the map: with anything new, moved or grown, it is another one.</summary>
    private long MarkOf()
    {
        var mark = new HashCode();
        foreach (Sprout each in Sprouts)
            mark.Add(HashCode.Combine(each.Sheet.Wide, each.Sheet.Art.Length, each.From, each.Corner, each.Flip, each.Dye));
        foreach (House each in Houses)
            mark.Add(HashCode.Combine(each.X, each.Foot, each.Wide, each.Tall, each.Layers.Count));
        foreach (Vector3 each in Lamps)
            mark.Add(each);
        return ((long)Sprouts.Count << 32) ^ mark.ToHashCode();
    }

    public static void Forget() => Shared.Clear();

    /// <summary>The order of a layer by its name, as the game reads them; -1 for the ones that are not drawn.</summary>
    private static int OrderOf(string layer)
    {
        (int kind, int length) = layer.StartsWith("Back", StringComparison.Ordinal) ? (0, 4)
            : layer.StartsWith("Buildings", StringComparison.Ordinal) ? (1, 9)
            : layer.StartsWith("Front", StringComparison.Ordinal) ? (2, 5)
            : layer.StartsWith("AlwaysFront", StringComparison.Ordinal) ? (3, 11) : (-1, 0);
        return kind < 0 ? -1 : kind * 100 + 50 + (int.TryParse(layer[length..], out int extra) ? Math.Clamp(extra, -49, 49) : 0);
    }

    private IEnumerable<bool> Read()
    {
        ReadSky();
        yield return true;
        if (Dark)
            ReadNight();
        foreach (Layer layer in Map.Layers.Where(static each => OrderOf(each.Id) >= 0).OrderBy(static each => OrderOf(each.Id)))
        {
            int order = OrderOf(layer.Id), kind = order / 100, cols = Math.Min(Cols, layer.LayerWidth);
            Dictionary<Point, int>? lit = layer.Id is "Back" or "Buildings" or "Front" or "AlwaysFront" ? _night[kind] : null;
            for (int y = 0; y < Math.Min(Rows, layer.LayerHeight); y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    if (layer.Tiles[x, y] is not { TileSheet: { } sheet } tile)
                        continue;
                    int index = tile is AnimatedTile { TileFrames.Length: > 0 } alive ? alive.TileFrames[0].TileIndex : tile.TileIndex;
                    Stamp? day = null;
                    if (lit != null && lit.TryGetValue(new Point(x, y), out int night) && night != index)
                    {
                        day = StampOf(sheet, index);
                        index = night;
                    }
                    Stamp? stamp = StampOf(sheet, index);
                    if (stamp == null)
                        continue;
                    if (day != null)
                        stamp = Glowing(stamp, day);
                    if (kind == 0)
                    {
                        Ground.Add(new Spot(stamp, (short)x, (short)y, (short)order));
                        stamp.Floor = true;
                        if (stamp.Wet || tile.Properties.ContainsKey("Water"))
                            Wet[y * Cols + x] = true;
                    }
                    else
                    {
                        Above.Add(new Spot(stamp, (short)x, (short)y, (short)order));
                    }
                }
                if ((y & 3) == 3)
                    yield return true;
            }
            yield return true;
        }
        Hollow();
        yield return true;
        ReadLiving();
        _mark = MarkOf();
    }

    /// <summary>
    /// Where nobody gets to, many maps are painted black. From the air that would be a great black slab, so there it is as if there
    /// were nothing, and the island has the shape of what can be seen. A black hole in the middle, like the mouth of a cave, stays.
    /// </summary>
    private void Hollow()
    {
        const int least = 8, inside = 24;
        var over = new short[Cols * Rows];              // the order of the black tile that covers each one, or zero
        void Cover(List<Spot> spots)
        {
            foreach (Spot spot in spots)
            {
                int at = spot.Y * Cols + spot.X;
                if (spot.Stamp.Full)
                    over[at] = spot.Stamp.Void && !Wet[at] ? spot.Order : (short)0;
            }
        }
        Cover(Ground);
        Cover(Above);

        var seen = new bool[over.Length];
        var region = new List<int>();
        bool any = false;
        for (int start = 0; start < over.Length; start++)
        {
            if (over[start] == 0 || seen[start])
                continue;
            region.Clear();
            region.Add(start);
            seen[start] = true;
            bool ends = false;
            for (int k = 0; k < region.Count; k++)
            {
                int at = region[k], x = at % Cols, y = at / Cols;
                ends |= x == 0 || y == 0 || x == Cols - 1 || y == Rows - 1;
                foreach ((int i, int j) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
                {
                    int near = j * Cols + i;
                    if (i < 0 || j < 0 || i >= Cols || j >= Rows || seen[near] || over[near] == 0)
                        continue;
                    seen[near] = true;
                    region.Add(near);
                }
            }
            if (region.Count >= (ends ? least : inside))
            {
                any = true;
                continue;
            }
            foreach (int at in region)
                over[at] = 0;
        }
        // and a place that is all black is how somebody wanted it
        if (!any || over.Count(static each => each == 0) * 50 < over.Length)
            return;
        bool IsUnder(Spot spot) => spot.Order <= over[spot.Y * Cols + spot.X];
        Ground.RemoveAll(IsUnder);
        Above.RemoveAll(IsUnder);
    }

    /// <summary>What every place shares: the waves and the cliffs of the season.</summary>
    private void ReadSky()
    {
        Tide = _place.waterColor.Value;
        Waves = Dots.Cut(Dots.Of(Game1.mouseCursors), new Rectangle(0, 2064, 64, 64));
        string name = $"Maps/{Season.ToString().ToLowerInvariant()}_outdoorsTileSheet";
        Dots.Sheet cliffs = Dots.Of(Game1.content.Load<Texture2D>(name));
        TileLore.Learn(name, cliffs.Art, cliffs.Wide);
        Rock = Dots.Cut(cliffs, new Rectangle(17 * 16, 18 * 16, 48, 48));
        Dots.Sheet more = Dots.Of(Game1.content.Load<Texture2D>(name + "2"));
        TileLore.Learn(name + "2", more.Art, more.Wide);
    }

    private Stamp? StampOf(TileSheet sheet, int index)
    {
        if (_stamps.TryGetValue((sheet, index), out Stamp? known))
            return known;
        int number = _sheets.IndexOf(sheet);
        if (number < 0)
        {
            number = _sheets.Count;
            _sheets.Add(sheet);
        }
        Texture2D? texture = null;
        try
        {
            texture = Game1.content.Load<Texture2D>(sheet.ImageSource);
        }
        catch (Microsoft.Xna.Framework.Content.ContentLoadException)
        {
            // a sheet that nobody can find: the game would not draw it either
        }
        Dots.Sheet dots = Dots.Of(texture);
        int cols = Math.Max(1, Math.Min(sheet.SheetWidth, dots.Wide / 16)), col = index % cols, row = index / cols;
        var from = new Rectangle(col * 16, row * 16, 16, 16);
        if (texture == null || !dots.Has(from))
            return _stamps[(sheet, index)] = null;
        if (!Shared.TryGetValue((texture, col, row), out uint[]? art))
            Shared[(texture, col, row)] = art = Dots.Cut(dots, from);
        if (Array.TrueForAll(art, static each => each >> 24 == 0))
            return _stamps[(sheet, index)] = null;              // an empty tile, that only says that nobody can walk there
        var stamp = new Stamp { Dots = art, Sheet = number, Col = col, Row = row, Lay = TileLore.Kind(sheet.ImageSource, cols, index, art) };
        Measure(stamp);
        (Dots.Sheet summer, Dots.Sheet? fall) = Year(sheet, dots);
        stamp.Leafy = IsGreen(summer, from) && (fall == null || Changes(summer, fall.Value, from));
        stamp.Wet = sheet.TileIndexProperties[index].TryGetValue("Water", out xTile.ObjectModel.PropertyValue? water) && water?.ToString() != "I";
        return _stamps[(sheet, index)] = stamp;
    }

    /// <summary>The same sheet in summer, when every leaf is green, and in fall, when the leaves change and the roofs do not. If it has no seasons, the one that is used.</summary>
    private (Dots.Sheet Summer, Dots.Sheet? Fall) Year(TileSheet sheet, in Dots.Sheet now)
    {
        if (_years.TryGetValue(sheet, out (Dots.Sheet Summer, Dots.Sheet? Fall) known))
            return known;
        int slash = sheet.ImageSource.LastIndexOfAny(new[] { '/', '\\' }) + 1, line = sheet.ImageSource.IndexOf('_', slash);
        if (line < 0 || sheet.ImageSource[slash..line].ToLowerInvariant() is not ("spring" or "summer" or "fall" or "winter"))
            return _years[sheet] = (now, null);

        Dots.Sheet? In(string season, in Dots.Sheet like)
        {
            string name = sheet.ImageSource[..slash] + season + sheet.ImageSource[line..];
            if (!Game1.content.DoesAssetExist<Texture2D>(name))
                return null;
            Dots.Sheet other = Dots.Of(Game1.content.Load<Texture2D>(name));
            return other.Wide == like.Wide && other.Tall >= like.Tall ? other : null;
        }

        return _years[sheet] = (In("summer", now) ?? now, In("fall", now));
    }

    /// <summary>Whether a tile looks different in both sheets.</summary>
    private static bool Changes(in Dots.Sheet summer, in Dots.Sheet fall, Rectangle from)
    {
        if (!summer.Has(from) || !fall.Has(from))
            return true;
        int drawn = 0, changed = 0;
        for (int y = from.Top; y < from.Bottom; y++)
        {
            for (int x = from.Left; x < from.Right; x++)
            {
                uint a = summer.Art[y * summer.Wide + x], b = fall.Art[y * fall.Wide + x];
                if (a >> 24 < 128)
                    continue;
                drawn++;
                int far = Math.Abs((int)(a & 255) - (int)(b & 255)) + Math.Abs((int)(a >> 8 & 255) - (int)(b >> 8 & 255)) + Math.Abs((int)(a >> 16 & 255) - (int)(b >> 16 & 255));
                changed += far > 24 ? 1 : 0;
            }
        }
        return changed * 8 > drawn;
    }

    private static bool IsGreen(in Dots.Sheet sheet, Rectangle from)
    {
        if (!sheet.Has(from))
            return false;
        int drawn = 0, green = 0;
        for (int y = from.Top; y < from.Bottom; y++)
        {
            for (int x = from.Left; x < from.Right; x++)
            {
                uint c = sheet.Art[y * sheet.Wide + x];
                if (c >> 24 < 128)
                    continue;
                int r = (int)(c & 255), g = (int)(c >> 8 & 255), b = (int)(c >> 16 & 255);
                drawn++;
                green += g > r + 6 && g >= b ? 1 : 0;
            }
        }
        return drawn > 0 && green > drawn * 0.5f;
    }

    /// <summary>All of the same color, and almost black.</summary>
    private static bool IsDark(uint[] dots)
    {
        foreach (uint each in dots)
        {
            for (int n = 0; n < 24; n += 8)
            {
                int value = (int)(each >> n & 255);
                if (value > 44 || Math.Abs(value - (int)(dots[0] >> n & 255)) > 8)
                    return false;
            }
        }
        return true;
    }

    private static void Measure(Stamp stamp)
    {
        int all = 0, north = 0, south = 0, west = 0, east = 0, faint = 0;
        for (int k = 0; k < 256; k++)
        {
            uint a = stamp.Dots[k] >> 24;
            if (a >= 128)
                continue;
            faint += a > 0 ? 1 : 0;
            all++;
            north += k < 16 ? 1 : 0;
            south += k >= 240 ? 1 : 0;
            west += (k & 15) == 0 ? 1 : 0;
            east += (k & 15) == 15 ? 1 : 0;
        }
        stamp.Full = all == 0;
        stamp.Void = stamp.Full && IsDark(stamp.Dots);
        stamp.Solid = all < 120;
        stamp.Faint = all > 232 && faint > 0;
        stamp.Ends = south > 3;
        stamp.Open = (north > 8 ? Relief.Drop.North : 0) | (south > 8 ? Relief.Drop.South : 0) | (west > 8 ? Relief.Drop.West : 0) | (east > 8 ? Relief.Drop.East : 0);
    }

    /// <summary>The tiles that change when it gets dark.</summary>
    private void ReadNight()
    {
        string[] words = _place.GetMapPropertySplitBySpaces("NightTiles");
        for (int k = 0; k + 3 < words.Length; k += 4)
        {
            int layer = words[k] switch { "Back" => 0, "Buildings" => 1, "Front" => 2, "AlwaysFront" => 3, _ => -1 };
            if (layer < 0 || !int.TryParse(words[k + 1], out int x) || !int.TryParse(words[k + 2], out int y) || !int.TryParse(words[k + 3], out int index))
                continue;
            if (index is 726 or 720 && Game1.MasterPlayer.mailReceived.Contains("pamHouseUpgrade"))
                continue;
            (_night[layer] ??= new Dictionary<Point, int>())[new Point(x, y)] = index;
        }
    }

    /// <summary>A lit window: the dots that are brighter than by day give their own light.</summary>
    private static Stamp Glowing(Stamp night, Stamp day)
    {
        var art = (uint[])night.Dots.Clone();
        for (int k = 0; k < art.Length; k++)
        {
            uint a = art[k], b = day.Dots[k];
            if (a >> 24 == 255 && a != b && (a & 255) + (a >> 8 & 255) > 300 && (a & 255) + (a >> 8 & 255) > (b & 255) + (b >> 8 & 255))
                art[k] = a & 0xffffff | Picture.Glow << 24;
        }
        return new Stamp { Dots = art, Sheet = night.Sheet, Col = day.Col, Row = day.Row, Lay = night.Lay, Open = night.Open, Wet = night.Wet, Full = night.Full, Solid = night.Solid, Ends = night.Ends, Leafy = day.Leafy };
    }

    private void ReadLamps()
    {
        foreach (string property in new[] { "Light", "WindowLight" })
        {
            string[] words = _place.GetMapPropertySplitBySpaces(property);
            for (int k = 0; k + 1 < words.Length; k += 3)
            {
                if (int.TryParse(words[k], out int x) && int.TryParse(words[k + 1], out int y))
                    Lamps.Add(new Vector3(x + 0.5f, y + 0.5f, property == "Light" ? 4.6f : 3f));
            }
        }
        foreach ((Vector2 tile, StardewValley.Object thing) in _place.objects.Pairs)
        {
            if (thing.lightSource != null)
                Lamps.Add(new Vector3(tile.X + 0.5f, tile.Y + 0.5f, 3.6f));
        }
        foreach (House house in Houses)
        {
            float middle = house.X + house.Wide / 32f;
            if (!house.IsCarved)
            {
                Lamps.Add(new Vector3(middle, house.Foot + 0.4f, 3.4f));
                continue;
            }
            // what is carved has its light where its lamps are
            foreach (Vector3 lamp in (house.Tall == Fieldworks.HangarTall ? Fieldworks.Hangar : Fieldworks.Strip).Lamps)
                Lamps.Add(new Vector3(middle + lamp.X / Island.T, house.Foot - house.Deep / 2f - lamp.Z / Island.T, 2.7f));
        }
        foreach (StardewValley.Buildings.Building building in _place.buildings)
        {
            if (building.buildingType.Value == Air.Ground.Strips.PostId)
                Lamps.Add(new Vector3(building.tileX.Value + 1f, building.tileY.Value + 0.5f, 2.7f));
        }
    }
}
