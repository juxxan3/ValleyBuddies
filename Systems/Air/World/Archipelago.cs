using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Land;

namespace ValleyBuddies.Systems.Air.World;

/// <summary>A place of the sky, and how much of it is ready.</summary>
internal sealed class Haven
{
    public readonly Plot Plot;

    public Haven(Plot plot) => Plot = plot;

    /// <summary>Whether the farmer has been there on foot. If not, all that is seen are clouds.</summary>
    public bool Known { get; internal set; }

    /// <summary>What is painted now; null while there is nothing to show yet.</summary>
    public Island? Shown { get; internal set; }

    /// <summary>It could not be read or raised, and it will not be tried again until another day.</summary>
    public bool Failed { get; internal set; }

    internal Survey? Read;
    internal Task<Island>? Work;

    /// <summary>What was read has to be looked at again, or what is raised is older than what was read.</summary>
    internal bool Doubtful, Old;

    /// <summary>The clouds that hide a place where nobody has been.</summary>
    internal Piece[]? Veil;
}

/// <summary>
/// All the islands of the sky. It reads the places little by little, the nearest ones first, raises them away from the game, and
/// lets go of the fine detail of the ones that are left behind.
/// </summary>
internal sealed class Archipelago
{
    /// <summary>Closer than this an island needs its fine ground; farther than the second it lets it go, and beyond the third nobody reads it.</summary>
    private const float Close = 74f, Gone = 128f, Reach = 560f;
    private const int Hands = 2;

    private static Archipelago? _now;

    private readonly List<Haven> _all = new();
    private readonly Dictionary<string, Haven> _byName = new(StringComparer.OrdinalIgnoreCase);
    private Haven? _reading;
    private bool _tidied;

    public readonly Atlas Atlas;

    public IReadOnlyList<Haven> All => _all;

    /// <summary>The longest that the game had to wait for a step, in milliseconds.</summary>
    public double Longest { get; private set; }

    private Archipelago(Atlas atlas)
    {
        Atlas = atlas;
        foreach (Plot plot in atlas.Plots)
            _all.Add(_byName[plot.Name] = new Haven(plot));
    }

    /// <summary>The sky of this farm. It is drawn once, unless a place has come or gone since then.</summary>
    public static Archipelago Now
    {
        get
        {
            if (_now == null || _now.IsStale())
                _now = new Archipelago(Atlas.Draw());
            return _now;
        }
    }

    public static void Forget()
    {
        _now = null;
        Survey.Forget();
        Dots.Forget();
    }

    private bool IsStale() => _all.Exists(static each => Game1.getLocationFromName(each.Plot.Name) is not { Map.Layers.Count: > 0 } place || place.Map.Layers[0].LayerWidth != each.Plot.Cols || place.Map.Layers[0].LayerHeight != each.Plot.Rows);

    public Haven? Of(string name) => Atlas.Of(name) is { } plot ? _byName.GetValueOrDefault(plot.Name) : null;

    /// <summary>The place that is over or nearest to a point, and how far its shore is.</summary>
    public Haven? Nearest(float x, float y, out float away)
    {
        Haven? best = null;
        away = float.MaxValue;
        foreach (Haven each in _all)
        {
            float far = each.Plot.Away(x, y);
            if (far < away)
                (best, away) = (each, far);
        }
        return best;
    }

    /// <summary>How low the sea of clouds is.</summary>
    public const float SeaLevel = -2.4f;

    /// <summary>The height of the highest thing that there is at a point: a roof, the top of a tree, a hill, or the sea of clouds.</summary>
    public float TopAt(float x, float y)
    {
        foreach (Haven each in _all)
        {
            Plot plot = each.Plot;
            if (x < plot.X || y < plot.Y || x >= plot.X + plot.Cols || y >= plot.Y + plot.Rows)
                continue;
            if (each.Shown is { } island)
                return MathF.Max(SeaLevel, island.TopAt(x, y));
            // the clouds that hide a place are high in the middle
            float rim = MathF.Min(MathF.Min(x - plot.X, plot.X + plot.Cols - x), MathF.Min(y - plot.Y, plot.Y + plot.Rows - y));
            return MathF.Min(9f, SeaLevel + rim * 0.7f);
        }
        return SeaLevel;
    }

    /// <summary>How much light the lamps of the ground give at night to whatever is over them: less and less as it goes up.</summary>
    public byte LampAt(Vector3 at)
    {
        foreach (Haven each in _all)
        {
            if (each.Shown is { Lamps: not null } island && island.Has(at.X, at.Y))
                return (byte)Math.Max(Dot.Dim, island.LampAt(at.X, at.Y) * Math.Clamp(1.2f - (at.Z - island.HighAt(at.X, at.Y)) / 7f, 0f, 1f));
        }
        return Dot.Dim;
    }

    // ------------------------------------------------------------------ before each flight
    /// <summary>A new flight: what is known of each place, and what may have changed since the last one.</summary>
    public void Wake(Farmer who)
    {
        foreach (Haven each in _all)
        {
            each.Known = each.Plot.Name == "Farm" || who.locationsVisited.Contains(each.Plot.Name) || ReferenceEquals(Atlas.Today(each.Plot.Name), who.currentLocation);
            each.Failed = false;
            each.Doubtful = each.Read != null;
        }
        Longest = 0;
    }

    /// <summary>What there is right now at a place that somebody is about to see from very near is read at once, behind the curtain.</summary>
    public void Hurry(Haven haven)
    {
        while (!haven.Failed && NeedsReading(haven))
            Read(haven, 1000);
        if (haven.Work == null && !haven.Failed && (haven.Shown == null || haven.Old || haven.Shown.Least > 0))
            Raise(haven);
    }

    // ------------------------------------------------------------------ little by little
    /// <summary>Goes on with the work for about that long. What takes longest is done on other threads.</summary>
    /// <param name="milliseconds">How long the game can wait.</param>
    public void Tick(Vector2 eye, double milliseconds)
    {
        var clock = Stopwatch.StartNew();
        int busy = 0;
        foreach (Haven each in _all)
        {
            if (each.Work is { IsCompleted: true } done)
                Take(each, done);
            busy += each.Work != null ? 1 : 0;
            float away = each.Plot.Away(eye.X, eye.Y);
            if (each.Shown is { Least: 0 } full && away > Gone)
                each.Shown = full.Light();
        }

        for (; busy < Hands; busy++)
        {
            Haven? next = Nearest(eye, Reach, static (each, away) => each.Work == null && !each.Failed && !NeedsReading(each) && each.Read != null && (each.Shown == null || each.Old || each.Shown.Least > 0 && away < Close));
            if (next == null)
                break;
            Raise(next);
        }

        while (clock.Elapsed.TotalMilliseconds < milliseconds)
        {
            // whoever has been started is finished, unless another one is needed much sooner
            if (_reading == null || !NeedsReading(_reading))
                _reading = Nearest(eye, Reach, static (each, _) => !each.Failed && each.Work == null && NeedsReading(each));
            if (_reading == null)
            {
                Tidy();
                break;
            }
            Read(_reading, milliseconds - clock.Elapsed.TotalMilliseconds);
        }
        Longest = Math.Max(Longest, clock.Elapsed.TotalMilliseconds);
    }

    private static bool NeedsReading(Haven haven) => haven.Known && (haven.Read is not { Done: true } || haven.Doubtful);

    private Haven? Nearest(Vector2 eye, float limit, Func<Haven, float, bool> suits)
    {
        Haven? best = null;
        float least = limit;
        foreach (Haven each in _all)
        {
            float away = each.Plot.Away(eye.X, eye.Y);
            if (away < least && suits(each, away))
                (best, least) = (each, away);
        }
        return best;
    }

    private void Read(Haven haven, double milliseconds)
    {
        _tidied = false;
        if (Atlas.Today(haven.Plot.Name) is not { Map: not null } place)
        {
            haven.Failed = true;
            return;
        }
        bool dark = Game1.isDarkOut(place);
        if (haven.Read is { Done: true } known && known.Holds(place, dark))
        {
            haven.Doubtful = false;
            haven.Old |= known.Renew();
            return;
        }
        if (haven.Read == null || haven.Read.Done || !haven.Read.Holds(place, dark))
        {
            haven.Read = Survey.Of(place, dark);
            haven.Doubtful = false;
        }
        if (haven.Read == null || haven.Read.Work(milliseconds) && haven.Read.Fault is { } fault && Complain(haven, fault))
            haven.Failed = true;
        else if (haven.Read.Done)
            haven.Old = true;
    }

    private static void Raise(Haven haven)
    {
        Survey read = haven.Read!;
        haven.Old = false;
        haven.Work = Task.Run(() => Builder.Build(read));
    }

    private static void Take(Haven haven, Task<Island> done)
    {
        haven.Work = null;
        if (done.IsFaulted)
        {
            haven.Failed = true;
            Complain(haven, done.Exception?.InnerException?.ToString() ?? "unknown");
            return;
        }
        Island island = done.Result;
        (island.X, island.Y) = (haven.Plot.X, haven.Plot.Y);
        haven.Shown = island;
    }

    private static bool Complain(Haven haven, string fault)
    {
        ModEntry.ModMonitor?.Log($"[Air] '{haven.Plot.Name}' stays behind its clouds, because it could not be raised: {fault}", StardewModdingAPI.LogLevel.Trace);
        return true;
    }

    /// <summary>With everything read, the sheets of the game are let go.</summary>
    private void Tidy()
    {
        if (_tidied)
            return;
        _tidied = true;
        Dots.Forget();
        Survey.Forget();
    }

    /// <summary>The light of a place has changed: its windows are lit one island at a time.</summary>
    public void Look(Vector2 eye)
    {
        foreach (Haven each in _all)
        {
            if (each.Read is { Done: true } read && !each.Doubtful && each.Work == null && each.Plot.Away(eye.X, eye.Y) < Reach && Atlas.Today(each.Plot.Name) is { } place && !read.Holds(place, Game1.isDarkOut(place)))
                each.Doubtful = true;
        }
    }

    // ------------------------------------------------------------------ what is painted
    /// <summary>Puts in the image the islands that there are, and heaps of clouds where nobody has been.</summary>
    public void Gather(Scene scene)
    {
        var eye = new Vector2(scene.Lens.X, scene.Lens.Y);
        foreach (Haven each in _all)
        {
            if (each.Shown is { } island)
            {
                scene.Islands.Add(island);
            }
            else if (each.Plot.Away(eye.X, eye.Y) < 340f)
            {
                scene.Clouds.AddRange(each.Veil ??= Heap(each.Plot));
            }
        }
    }

    /// <summary>A mountain of clouds as big as the place that it hides.</summary>
    private static Piece[] Heap(Plot plot)
    {
        Picture[] puffs = CloudStuff.Puffs;
        int many = Math.Clamp(plot.Cols * plot.Rows / 170, 12, 60), seed = plot.Name.Length * 53 + plot.Cols * 7 + plot.Rows;
        var heap = new Piece[many];
        for (int k = 0; k < many; k++)
        {
            float u = Grain.Dice(k, seed), v = Grain.Dice(seed, k), size = Grain.Dice(k + 77, seed), middle = 1f - MathF.Max(MathF.Abs(u - 0.5f), MathF.Abs(v - 0.5f)) * 2f, half = 7f + size * 9f;
            Picture art = puffs[k % puffs.Length];
            heap[k] = new Piece { Art = art, X = plot.X + u * plot.Cols, Foot = plot.Y + v * plot.Rows, Base = -5f + middle * 7f, Half = half, High = half * 2f * art.Tall[0] / art.Wide[0], Shape = Shape.Cloud, Flip = (k & 1) == 0 };
        }
        return heap;
    }

    /// <summary>Whether what is painted of a place is how it is today.</summary>
    public bool IsFresh(Haven haven) => haven.Shown is { Least: 0 } && haven.Work == null && !haven.Old && !NeedsReading(haven);

    public bool AllReady(Vector2 eye, float limit) => Nearest(eye, limit, static (each, _) => each.Known && !each.Failed && (each.Shown == null || NeedsReading(each))) == null;
}
