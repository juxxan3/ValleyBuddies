using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Systems.Wardrobe;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The paintings of the kitchen: the long room with two holes where its windows are, the valley that is seen through them,
/// the tools, and the twenty-four dishes as they look when they are brought to the table.
/// </summary>
internal static class KitchenArt
{
    internal const string BitsAsset = "assets/workshop/kitchen_bits.png", DishesAsset = "assets/workshop/kitchen_dishes.png";

    internal static Texture2D Room => WardrobeModule.Art("assets/workshop/kitchen.png");

    internal static Texture2D Bits => WardrobeModule.Art(BitsAsset);

    internal static Texture2D View => WardrobeModule.Art("assets/workshop/kitchen_view.png");

    internal static readonly Rectangle
        PlateUp = new(479, 498, 15, 15), PlateRing = new(452, 469, 19, 19), Sack = new(476, 309, 33, 44), SackLow = new(259, 427, 33, 30), Scoop = new(404, 527, 20, 12),
        Minus = new(341, 527, 13, 13), Plus = new(355, 527, 13, 13), Portions = new(369, 527, 20, 13),
        Slab = new(253, 0, 236, 126), Knife = new(490, 0, 20, 108), JugBack = new(365, 133, 62, 76), JugFront = new(428, 133, 62, 76),
        PotBack = new(0, 133, 158, 100), PotFront = new(159, 133, 158, 100), Spoon = new(318, 133, 17, 92),
        Pan = new(119, 368, 192, 48), CakeRaw = new(406, 427, 92, 26), CakeDone = new(339, 498, 92, 26), PattyRaw = new(432, 498, 46, 18), PattyDone = new(284, 527, 46, 18), Stick = new(0, 552, 104, 5),
        BowlBack = new(0, 234, 148, 74), BowlFront = new(149, 234, 148, 74), Whisk = new(336, 133, 28, 92),
        RollingPin = new(0, 527, 172, 24), Peel = new(298, 234, 100, 70), Dial = new(0, 427, 41, 41), DialHand = new(502, 234, 5, 17),
        Table = new(0, 0, 252, 132), Bread = new(147, 427, 52, 36), Cloche = new(399, 234, 102, 64), Tray = new(173, 527, 110, 24), Candle = new(491, 133, 16, 34),
        Coal = new(200, 427, 58, 36), Crown = new(472, 469, 24, 18), Crumbs = new(443, 527, 9, 6),
        Spoons = new(0, 559, 40, 46), ChalkCoin = new(41, 559, 9, 9), ChalkBolt = new(51, 559, 9, 9), ChalkFire = new(61, 559, 9, 9);

    internal static readonly Rectangle[]
        Swirl =
        {
            new(293, 427, 112, 28), new(0, 469, 112, 28), new(113, 469, 112, 28), new(226, 469, 112, 28), new(339, 469, 112, 28), new(0, 498, 112, 28), new(113, 498, 112, 28), new(226, 498, 112, 28),
        },
        Dough = { new(0, 309, 118, 58), new(119, 309, 118, 58), new(238, 309, 118, 58), new(357, 309, 118, 58), new(0, 368, 118, 58) },
        Bellows = { new(312, 368, 80, 48), new(393, 368, 80, 48) },
        Wick = { new(499, 427, 9, 14), new(497, 469, 9, 14), new(495, 498, 9, 14), new(331, 527, 9, 14) },
        Flowers = { new(474, 368, 34, 40), new(42, 427, 34, 40), new(77, 427, 34, 40), new(112, 427, 34, 40) },
        Bubbles = { new(435, 527, 7, 7), new(425, 527, 9, 9), new(390, 527, 13, 13) };

    /// <summary>The colors of the crockery: porcelain, terracotta, blue, green, wood and slate.</summary>
    internal static readonly Color[] Crockery = { new(244, 244, 248), new(236, 148, 100), new(128, 176, 238), new(150, 212, 136), new(226, 174, 108), new(160, 170, 200) };

    /// <summary>The skies of the windows, in the order of dawn, day, sunset, night and gray; and the hills of each season.</summary>
    internal static Rectangle SkyOf(int sky) => CellOf(sky);

    internal static Rectangle HillsOf(int season) => CellOf(5 + season);

    private static Rectangle CellOf(int cell) => new(cell % 3 * 184, cell / 3 * 88, 184, 88);
}

/// <summary>
/// A dish as it is seen on the table: its own drawing, the crockery it is served in and the color of what it is made of. It can
/// be shown still raw, sketched in chalk, and eaten little by little until only the crockery is left. What is solid is bitten
/// and what stays in the air falls on the plate; what is liquid goes down.
/// </summary>
internal sealed class DishPicture : IDisposable
{
    internal const int Wide = 72, Tall = 56;

    private const int Soup = 2, Skewer = 3, Stew = 6, Juice = 12, Jam = 23, Layers = 5, LidRow = 17, CrumbSize = 24;

    /// <summary>The point it stands on.</summary>
    internal static readonly Vector2 Foot = new(36f, 52f);

    /// <summary>Where the garnish goes on each kind of dish.</summary>
    private static readonly Point[] GarnishSpots =
    {
        new(36, 15), new(36, 25), new(42, 30), new(36, 24), new(36, 22), new(36, 24), new(36, 16), new(36, 32), new(36, 14), new(36, 22), new(36, 28), new(48, 14),
        new(30, 12), new(36, 24), new(36, 16), new(36, 14), new(36, 24), new(36, 28), new(36, 20), new(36, 24), new(46, 37), new(36, 12), new(36, 8), new(36, 20),
    };

    private static readonly Color DoughTone = new(246, 226, 184), ChalkTone = new(238, 242, 232);

    private readonly int _kind;
    private readonly Color _tone;

    /// <summary>The dish and, apart, what is left when nobody can eat any more: the crockery, the glass, the skewer.</summary>
    private readonly Color[] _pixels = new Color[Wide * Tall], _left = new Color[Wide * Tall];
    private readonly bool[] _isFood = new bool[Wide * Tall];

    /// <summary>The lowest food of each column: nothing falls below it.</summary>
    private readonly int[] _floor = new int[Wide];
    private List<int>? _level;
    private Texture2D? _raw;
    private int _foodLeft, _foodAll;
    private bool _isLoose;

    private DishPicture(int kind, int plate, Color filling, int garnish, bool isChalk)
    {
        _kind = Math.Clamp(kind, 1, CraftCooking.TypeCount);
        _tone = filling;
        Color tone = KitchenArt.Crockery[Math.Clamp(plate, 0, KitchenArt.Crockery.Length - 1)];
        Color[] own = Layer(0), crockery = Layer(1), inside = Layer(2), cutlery = Layer(3), empty = Layer(4);
        for (int i = 0; i < _pixels.Length; i++)
        {
            _pixels[i] = Over(Tinted(inside[i], filling), Over(Tinted(crockery[i], tone), own[i]));
            _left[i] = Over(Tinted(empty[i], tone), cutlery[i]);
        }
        if (garnish > 0)
        {
            const int wide = 20, tall = 14;
            Color[] top = WorkArt.Read(new Rectangle((garnish - 1) * 22 + 1, 3 * Layers * Tall + 1, wide, tall), KitchenArt.DishesAsset);
            Point corner = GarnishSpots[_kind - 1] - new Point(10, 12);
            for (int y = 0; y < tall; y++)
            {
                for (int x = 0; x < wide; x++)
                {
                    int at = (corner.Y + y) * Wide + corner.X + x;
                    if (corner.X + x is < 0 or >= Wide || at < 0 || at >= _pixels.Length || top[y * wide + x].A == 0)
                        continue;
                    _pixels[at] = Over(top[y * wide + x], _pixels[at]);
                }
            }
        }
        for (int i = 0; i < _pixels.Length; i++)
        {
            // food is all that will not be there at the end
            if (_pixels[i] == _left[i])
                continue;
            _isFood[i] = true;
            _floor[i % Wide] = i / Wide;
            _foodAll++;
        }
        _foodLeft = _foodAll;
        Top = Math.Max(0, Array.FindIndex(_pixels, dot => dot.A > 40)) / Wide;
        Texture = CraftRegistry.ToTexture(isChalk ? Chalk() : _pixels, Wide, Tall);
    }

    internal Texture2D Texture { get; }

    /// <summary>The first row of the picture with something in it: some dishes are low and a glass with its straw is tall.</summary>
    internal int Top { get; }

    /// <summary>The same before it goes to the oven.</summary>
    internal Texture2D Raw
    {
        get
        {
            if (_raw is { IsDisposed: false })
                return _raw;
            var pale = new Color[_pixels.Length];
            for (int i = 0; i < pale.Length; i++)
                pale[i] = _isFood[i] ? Color.Lerp(_pixels[i], DoughTone, LightOf(_pixels[i]) < 62 ? 0.3f : 0.68f) : _pixels[i];
            return _raw = CraftRegistry.ToTexture(pale, Wide, Tall);
        }
    }

    /// <summary>How much of it has been eaten, from 0 to 1.</summary>
    internal float Eaten => _foodAll == 0 ? 1f : 1f - _foodLeft / (float)_foodAll;

    /// <summary>How many dots of the picture are food.</summary>
    internal int Size => _foodAll;

    private bool IsLiquid => _kind is Soup or Stew or Juice or Jam;

    internal static DishPicture Of(int kind, int plate, Color filling, int garnish) => new(kind, plate, filling, garnish, isChalk: false);

    /// <summary>Only an idea of a dish, as it is drawn on a blackboard.</summary>
    internal static DishPicture Sketch(int kind) => new(kind, 0, Color.White, 0, isChalk: true);

    /// <summary>What has its own color, the crockery in gray, what is inside in gray; and what is left at the end, its own color and the crockery.</summary>
    private Color[] Layer(int layer) => WorkArt.Read(new Rectangle((_kind - 1) % 8 * Wide, ((_kind - 1) / 8 * Layers + layer) * Tall, Wide, Tall), KitchenArt.DishesAsset);

    private static int LightOf(Color color) => (color.R * 3 + color.G * 6 + color.B) / 10;

    private static Color Tinted(Color gray, Color tint) => new(gray.R * tint.R / 255, gray.G * tint.G / 255, gray.B * tint.B / 255, gray.A);

    private static Color Over(Color top, Color under)
    {
        if (top.A == 255 || under.A == 0)
            return top.A == 0 ? under : top;
        int left = 255 - top.A;
        return new Color(top.R + under.R * left / 255, top.G + under.G * left / 255, top.B + under.B * left / 255, top.A + under.A * left / 255);
    }

    private Color[] Chalk()
    {
        var chalk = new Color[_pixels.Length];
        for (int i = 0; i < chalk.Length; i++)
        {
            if (_pixels[i].A < 40)
                continue;
            int x = i % Wide, y = i / Wide;
            bool isLine = LightOf(_pixels[i]) < 70, isDust = ((x + y) & 3) == 0;
            float strength = isLine ? ((x * 7 + y * 13) % 11 == 0 ? 0.45f : 0.92f) : isDust ? 0.24f : 0.06f;
            chalk[i] = ChalkTone * strength;
        }
        return chalk;
    }

    // ------------------------------------------------------------------ eating it
    /// <summary>A bite out of it, as large as this around a point of the picture; or a gulp of the same size, wherever it is.</summary>
    /// <returns>The mouthful itself and its corner in the picture, or nothing if there was nothing to eat there.</returns>
    internal (Texture2D Piece, Point Corner)? Bite(Vector2 at, float reach)
    {
        if (IsLiquid)
            return Gulp((int)(reach * reach * MathF.PI));
        var bitten = new List<int>();
        for (int i = 0; i < _pixels.Length; i++)
        {
            if (!_isFood[i])
                continue;
            float dx = i % Wide - at.X, dy = i / Wide - at.Y, away = MathF.Sqrt(dx * dx + dy * dy);
            // the edge of a bite has teeth
            if (away <= reach + 1.6f * MathF.Abs(MathF.Sin(MathF.Atan2(dy, dx) * 4f)) - 0.8f)
                bitten.Add(i);
        }
        return bitten.Count == 0 ? null : Take(bitten);
    }

    /// <summary>The cloth that covers a jar, taken off before anybody touches what is inside.</summary>
    internal (Texture2D Piece, Point Corner)? Uncover()
    {
        if (_kind != Jam)
            return null;
        var lid = new List<int>();
        for (int i = 0; i < LidRow * Wide; i++)
        {
            if (_isFood[i])
                lid.Add(i);
        }
        return lid.Count == 0 ? null : Take(lid);
    }

    /// <summary>These dots leave the dish, and with them the crumbs and the little that is left when it is almost empty.</summary>
    private (Texture2D Piece, Point Corner) Take(List<int> dots)
    {
        foreach (int i in dots)
            _isFood[i] = false;
        if (!IsLiquid)
        {
            bool isLast = _foodLeft - dots.Count < _foodAll * 0.07f;
            foreach (List<int> part in Parts())
            {
                if (!isLast && part.Count >= CrumbSize)
                    continue;
                foreach (int i in part)
                    _isFood[i] = false;
                dots.AddRange(part);
            }
        }
        _foodLeft -= dots.Count;
        _isLoose = true;

        int left = Wide, top = Tall, right = 0, bottom = 0;
        foreach (int i in dots)
            (left, top, right, bottom) = (Math.Min(left, i % Wide), Math.Min(top, i / Wide), Math.Max(right, i % Wide), Math.Max(bottom, i / Wide));
        int wide = right - left + 1, tall = bottom - top + 1;
        var piece = new Color[wide * tall];
        foreach (int i in dots)
            piece[(i / Wide - top) * wide + i % Wide - left] = _pixels[i];
        Show();
        return (CraftRegistry.ToTexture(piece, wide, tall), new Point(left, top));
    }

    /// <summary>The pieces the food is in, each with all of its dots.</summary>
    private List<List<int>> Parts()
    {
        var parts = new List<List<int>>();
        var isSeen = new bool[_isFood.Length];
        for (int first = 0; first < _isFood.Length; first++)
        {
            if (!_isFood[first] || isSeen[first])
                continue;
            var part = new List<int> { first };
            isSeen[first] = true;
            for (int n = 0; n < part.Count; n++)
            {
                int x = part[n] % Wide, y = part[n] / Wide;
                for (int around = 0; around < 9; around++)
                {
                    int toX = x + around % 3 - 1, toY = y + around / 3 - 1, to = toY * Wide + toX;
                    if (toX is < 0 or >= Wide || toY is < 0 or >= Tall || !_isFood[to] || isSeen[to])
                        continue;
                    isSeen[to] = true;
                    part.Add(to);
                }
            }
            parts.Add(part);
        }
        return parts;
    }

    /// <summary>What nothing holds any more falls one row. A skewer holds what is threaded on it.</summary>
    /// <returns>Whether something is still falling.</returns>
    internal bool Settle()
    {
        if (!_isLoose || IsLiquid || _kind == Skewer)
            return _isLoose = false;
        bool isFalling = false;
        foreach (List<int> part in Parts())
        {
            bool isHeld = false;
            foreach (int i in part)
                isHeld |= i / Wide >= _floor[i % Wide];
            if (isHeld)
                continue;
            isFalling = true;
            // from the bottom up, so that nothing is written over
            part.Sort((one, other) => other.CompareTo(one));
            foreach (int i in part)
            {
                (_pixels[i + Wide], _isFood[i + Wide]) = (_pixels[i], true);
                _isFood[i] = false;
            }
        }
        if (isFalling)
            Show();
        return _isLoose = isFalling;
    }

    /// <summary>So many dots of what is drunk, and what the spoon carries away.</summary>
    private (Texture2D Piece, Point Corner)? Gulp(int size)
    {
        if (_level == null)
        {
            _level = new List<int>();
            for (int i = 0; i < _isFood.Length; i++)
            {
                if (_isFood[i])
                    _level.Add(i);
            }
            // what goes first is at the end
            _level.Sort((one, other) => TurnOf(other).CompareTo(TurnOf(one)));
        }
        if (_level.Count == 0)
            return null;
        (Texture2D, Point) spoon = Spoonful();
        size = _level.Count - size < _foodAll * 0.07f ? _level.Count : Math.Min(size, _level.Count);
        for (int n = 0; n < size; n++)
        {
            _isFood[_level[^1]] = false;
            _level.RemoveAt(_level.Count - 1);
        }
        _foodLeft = _level.Count;
        if (_foodLeft > 0 && _kind is Juice or Jam)
            Surface();
        Show();
        return spoon;
    }

    /// <summary>In a glass it goes from the top to the bottom, and first of all the slice on its rim; in a bowl, from the edge to the middle.</summary>
    private float TurnOf(int i)
    {
        int x = i % Wide, y = i / Wide;
        float aside = AsideOf(i);
        return _kind switch
        {
            Juice when x < 33 && y < 24 && (x - 24) * (x - 24) + (y - 14) * (y - 14) < 92 => -100f + y,
            Juice or Jam => y + 3f * DeepOf(aside),
            _ => -(aside * aside * 0.4f + (y - 26.5f) * (y - 26.5f) / 42f),
        };
    }

    private static float AsideOf(int i) => (i % Wide + 0.5f - Wide / 2f) / 15f;

    /// <summary>How deep the round top of a glass is at this side of its middle, from 0 to 1.</summary>
    private static float DeepOf(float aside) => MathF.Sqrt(Math.Max(0f, 1f - aside * aside));

    /// <summary>The top of what is left in the glass, lighter than the rest.</summary>
    private void Surface()
    {
        float level = TurnOf(_level![^1]);
        if (level < 0f)
            return;
        foreach (int i in _level)
        {
            float left = 6f * DeepOf(AsideOf(i)) - (TurnOf(i) - level);
            if (left > 0f)
                _pixels[i] = Color.Lerp(_tone, Color.White, left > 1f ? 0.34f : 0.1f);
        }
    }

    /// <summary>An oval of it with the colors it had.</summary>
    private (Texture2D Piece, Point Corner) Spoonful()
    {
        const int wide = 13, tall = 9;
        int middle = _kind switch { Juice => 38, Jam => 43, _ => 26 };
        var piece = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                float u = (x - 6f) / 6.6f, v = (y - 4f) / 4.6f, away = u * u + v * v;
                if (away > 1f)
                    continue;
                int from = Math.Clamp(middle + y - 4, 0, Tall - 1) * Wide + Wide / 2 + x - 6;
                Color color = _level!.Count > 0 && _pixels[from] != _left[from] ? _pixels[from] : _tone;
                piece[y * wide + x] = away > 0.72f ? Color.Lerp(color, new Color(40, 16, 24), 0.5f) : color;
            }
        }
        return (CraftRegistry.ToTexture(piece, wide, tall), new Point(Wide / 2 - 6, middle - 4));
    }

    /// <summary>Not a crumb is left.</summary>
    internal void EatUp()
    {
        Array.Clear(_isFood);
        _foodLeft = 0;
        _isLoose = false;
        _level?.Clear();
        Show();
    }

    private void Show()
    {
        var pixels = new Color[_pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = _isFood[i] ? _pixels[i] : _left[i];
        Texture.SetData(pixels);
    }

    /// <summary>What is still left to eat nearest to a point of the picture.</summary>
    internal Vector2? NearestTo(Vector2 at)
    {
        Vector2? best = null;
        float least = float.MaxValue;
        for (int i = 0; i < _isFood.Length; i++)
        {
            if (!_isFood[i])
                continue;
            var place = new Vector2(i % Wide, i / Wide);
            float away = Vector2.DistanceSquared(place, at);
            if (away < least)
                (least, best) = (away, place);
        }
        return best;
    }

    /// <summary>Some place where there is still something to eat, on this side if there is.</summary>
    internal Vector2? FoodAt(Random dice, int side)
    {
        Vector2? best = null;
        float most = float.MinValue;
        for (int i = 0; i < 40; i++)
        {
            int at = dice.Next(_isFood.Length);
            if (!_isFood[at])
                continue;
            // from the top, and from the side of who eats
            float worth = side * (at % Wide - Wide / 2f) * 0.8f - at / Wide * 0.9f + dice.Next(8);
            if (worth > most)
                (most, best) = (worth, new Vector2(at % Wide, at / Wide));
        }
        return best;
    }

    internal void Draw(SpriteBatch b, Vector2 foot, float size, Color tint, Texture2D? instead = null) =>
        b.Draw(instead ?? Texture, new Vector2(MathF.Round(foot.X - Foot.X * size), MathF.Round(foot.Y - Foot.Y * size)), null, tint, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);

    public void Dispose()
    {
        Texture.Dispose();
        _raw?.Dispose();
    }
}

/// <summary>How an ingredient is made ready.</summary>
internal enum Handling { Cut, Pour, Crack }

/// <summary>
/// An ingredient seen from near: its own little drawing made four times as large without blurring it, and the loose pieces it
/// ends up in, so that a trout falls into the pot as trout and a melon as melon, whatever mod they come from.
/// </summary>
internal sealed class Morsel : IDisposable
{
    internal const int Times = 4, ChunkSide = 18, Chunks = 5;

    private static readonly Color Line = new(36, 16, 30);

    /// <summary>Things that are poured although the game does not count them as drinks.</summary>
    private static readonly HashSet<string> Liquids = new() { "247", "419", "340", "432", "772", "773", "725", "726", "306", "307", "308", "807" };

    private readonly Color[] _large;
    private readonly Dictionary<int, Texture2D> _turned = new();

    private Morsel(SObject item)
    {
        Item = item;
        Tint = CraftCooking.ColorOf(item);
        How = item.Category == SObject.EggCategory ? Handling.Crack
            : item.Category is SObject.MilkCategory or SObject.syrupCategory || Liquids.Contains(item.ItemId) || Game1.objectData.TryGetValue(item.ItemId, out var data) && data.IsDrink ? Handling.Pour : Handling.Cut;
        IsHard = IsStone(item);

        ParsedItemData look = ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId);
        Texture2D sheet = look.GetTexture();
        Rectangle source = Rectangle.Intersect(look.GetSourceRect(), sheet.Bounds);
        source = new Rectangle(source.X, source.Y, Math.Clamp(source.Width, 1, 16), Math.Clamp(source.Height, 1, 16));
        var small = new Color[source.Width * source.Height];
        sheet.GetData(0, source, small, 0, small.Length);
        Wide = source.Width * Times;
        Tall = source.Height * Times;
        _large = WorkArt.Double(WorkArt.Double(small, source.Width, source.Height), source.Width * 2, source.Height * 2);
        Texture = CraftRegistry.ToTexture(_large, Wide, Tall);

        int left = Wide, top = Tall, right = -1, bottom = -1;
        for (int i = 0; i < _large.Length; i++)
        {
            if (_large[i].A > 60)
                (left, top, right, bottom) = (Math.Min(left, i % Wide), Math.Min(top, i / Wide), Math.Max(right, i % Wide), Math.Max(bottom, i / Wide));
        }
        Filled = right < 0 ? new Rectangle(0, 0, Wide, Tall) : new Rectangle(left, top, right - left + 1, bottom - top + 1);
        Pieces = CraftRegistry.ToTexture(Break(), ChunkSide * Chunks, ChunkSide);
    }

    internal SObject Item { get; }

    internal Handling How { get; }

    /// <summary>Stones, gems and metal: the knife makes sparks.</summary>
    internal bool IsHard { get; }

    /// <summary>The color of what is inside.</summary>
    internal Color Tint { get; }

    internal int Wide { get; }

    internal int Tall { get; }

    internal Texture2D Texture { get; }

    /// <summary>The part of the picture where there is something.</summary>
    internal Rectangle Filled { get; }

    /// <summary>The loose pieces, one after another.</summary>
    internal Texture2D Pieces { get; }

    internal static Morsel Of(SObject item) => new(item);

    /// <summary>Whether somebody would break a tooth with it.</summary>
    internal static bool IsStone(Item? item) => item?.Category is SObject.GemCategory or SObject.mineralsCategory or SObject.metalResources or SObject.buildingResources;

    internal static Rectangle Piece(int which) => new(which % Chunks * ChunkSide, 0, ChunkSide, ChunkSide);

    internal bool Has(int x, int y) => x >= 0 && y >= 0 && x < Wide && y < Tall && _large[y * Wide + x].A > 60;

    /// <summary>Cubes of the drawing itself with their edges rounded, drops of what is liquid, and yolks.</summary>
    private Color[] Break()
    {
        var pixels = new Color[ChunkSide * Chunks * ChunkSide];
        List<Point> places = Densest();
        for (int which = 0; which < Chunks; which++)
        {
            Point from = places[which % places.Count];
            for (int y = 0; y < ChunkSide; y++)
            {
                for (int x = 0; x < ChunkSide; x++)
                {
                    float inside = Inside(which, x, y);
                    if (inside < 0f)
                        continue;
                    int to = y * ChunkSide * Chunks + which * ChunkSide + x;
                    if (inside < 1f)
                    {
                        pixels[to] = Line;
                        continue;
                    }
                    int u = from.X + x, v = from.Y + y;
                    Color own = How == Handling.Cut && u >= 0 && v >= 0 && u < Wide && v < Tall && _large[v * Wide + u].A > 200 ? _large[v * Wide + u] : Tint;
                    if (How == Handling.Crack)
                        own = new Color(255, 196, 64);
                    // the light comes from above, on the left
                    float light = (y < ChunkSide / 2 ? 0.12f : -0.10f) + (x < ChunkSide / 2 ? 0.05f : -0.08f) + (inside < 2f ? (y < ChunkSide / 2 ? 0.20f : -0.16f) : 0f);
                    pixels[to] = light >= 0f ? Color.Lerp(own, Color.White, light) : Color.Lerp(own, Line, -light);
                    pixels[to].A = 255;
                }
            }
        }
        return pixels;
    }

    /// <summary>How far inside of a piece a point is: below 0 outside, below 1 on its edge.</summary>
    private float Inside(int which, int x, int y)
    {
        float dx = x + 0.5f - ChunkSide / 2f, dy = y + 0.5f - ChunkSide / 2f;
        if (How != Handling.Cut)
        {
            // drops, some larger than others
            float size = (How == Handling.Crack ? 7.4f : 4.4f) + which % 3 * 0.9f;
            return size - MathF.Sqrt(dx * dx + dy * dy * (How == Handling.Crack ? 1.35f : 1f));
        }
        float half = 6.4f + (which * 5 % 3) * 0.7f, tall = 6f + (which * 7 % 3) * 0.7f, lean = (which % 3 - 1) * 0.12f;
        float ax = MathF.Abs(dx + dy * lean), ay = MathF.Abs(dy - dx * lean), corner = 3.2f;
        float qx = MathF.Max(0f, ax - half + corner), qy = MathF.Max(0f, ay - tall + corner);
        return ax > half - corner && ay > tall - corner ? corner - MathF.Sqrt(qx * qx + qy * qy) : MathF.Min(half - ax, tall - ay);
    }

    /// <summary>The corners from where the pieces with more of the drawing are taken.</summary>
    private List<Point> Densest()
    {
        var found = new List<(int Count, Point At)>();
        for (int y = Filled.Top; y <= Math.Max(Filled.Top, Filled.Bottom - ChunkSide); y += 4)
        {
            for (int x = Filled.Left; x <= Math.Max(Filled.Left, Filled.Right - ChunkSide); x += 4)
            {
                int count = 0;
                for (int i = 0; i < ChunkSide * ChunkSide; i += 5)
                {
                    int u = x + i % ChunkSide, v = y + i / ChunkSide;
                    count += u < Wide && v < Tall && _large[v * Wide + u].A > 200 ? 1 : 0;
                }
                found.Add((count, new Point(x, y)));
            }
        }
        found.Sort(static (a, b) => b.Count.CompareTo(a.Count));
        var chosen = new List<Point>();
        foreach ((_, Point at) in found)
        {
            if (chosen.Count < Chunks && chosen.TrueForAll(other => Math.Abs(other.X - at.X) + Math.Abs(other.Y - at.Y) >= 12))
                chosen.Add(at);
        }
        if (chosen.Count == 0)
            chosen.Add(Filled.Location);
        return chosen;
    }

    /// <summary>The whole ingredient turned about its middle, in a square with room for any position.</summary>
    internal Texture2D Turned(float turn)
    {
        int step = WorkArt.StepOf(turn);
        if (_turned.TryGetValue(step, out Texture2D? known))
            return known;
        int side = WorkArt.SideOf(new Rectangle(0, 0, Wide, Tall));
        return _turned[step] = CraftRegistry.ToTexture(WorkArt.Spin(WorkArt.Double(_large, Wide, Tall), Wide * 2, Tall * 2, 2, side, step), side, side);
    }

    public void Dispose()
    {
        Texture.Dispose();
        Pieces.Dispose();
        foreach (Texture2D picture in _turned.Values)
            picture.Dispose();
        _turned.Clear();
    }
}
