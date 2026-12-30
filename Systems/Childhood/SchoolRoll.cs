using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.GrownChildren.Stage;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>What a pupil is doing.</summary>
internal enum SchoolStep { Walks, Class, Plays, SaysBye }

/// <summary>A part of the day of a pupil: where, until when, and over which squares. The time is in minutes since midnight.</summary>
internal sealed record SchoolLeg(string Place, SchoolStep Step, float From, float To, Point[] Way, int Facing = 2)
{
    /// <summary>Squares per minute of the clock, as fast as the neighbors.</summary>
    internal const float Pace = 1.37f;

    /// <summary>Where they are at this time, in pixels, and which way they look.</summary>
    internal (Vector2 At, int Facing) Where(float now) => Along(Way, now - From, Facing);

    /// <summary>Where somebody is who started to walk some minutes ago.</summary>
    internal static (Vector2 At, int Facing) Along(Point[] way, float minutes, int facing)
    {
        float far = Math.Max(0f, minutes) * Pace;
        int step = (int)far;
        return way.Length == 1 ? (way[0].ToVector2() * 64f, facing)
            : step >= way.Length - 1 ? (way[^1].ToVector2() * 64f, Towards(way[^2], way[^1]))
            : (Vector2.Lerp(way[step].ToVector2(), way[step + 1].ToVector2(), far - step) * 64f, Towards(way[step], way[step + 1]));
    }

    private static int Towards(Point from, Point to) => to.X > from.X ? 1 : to.X < from.X ? 3 : to.Y < from.Y ? 0 : 2;
}

/// <summary>The class of today, with its hours. They come from the timetable that Penny really has, so with rain or a festival there is none.</summary>
internal sealed record SchoolHours(int Start, int End, Point Teacher, int Walk, Point Yard, int Bye, Point Farewell)
{
    internal const string Library = "ArchaeologyHouse";

    /// <summary>The little ones leave home before their teacher does.</summary>
    internal float Leave => Minutes(Start) - 30f;

    internal bool HasYard => Yard != Point.Zero;
    internal bool HasFarewell => Farewell != Point.Zero;

    internal static float Minutes(int time) => time / 100 * 60 + time % 100;

    internal static SchoolHours? Today()
    {
        if (Utility.isFestivalDay() || Game1.getCharacterFromName("Penny")?.Schedule is not { Count: > 1 } plan)
            return null;
        List<(int Time, SchedulePathDescription Stop)> stops = plan.OrderBy(static stop => stop.Key).Select(static stop => (stop.Key, stop.Value)).ToList();
        int at = stops.FindIndex(static stop => stop.Time < 1100 && stop.Stop.targetLocationName == Library);
        if (at < 0 || at + 1 >= stops.Count)
            return null;
        (int Time, Point Tile) Then(int which) => which < stops.Count ? (stops[which].Time, stops[which].Stop.targetLocationName == "Town" ? stops[which].Stop.targetTile : Point.Zero) : (0, Point.Zero);
        var yard = Then(at + 1);
        var farewell = yard.Tile == Point.Zero ? (0, Point.Zero) : Then(at + 2);
        return new SchoolHours(stops[at].Time, yard.Time, stops[at].Stop.targetTile, farewell.Item1, yard.Tile, Then(at + 3).Time, farewell.Item2);
    }
}

/// <summary>Somebody who goes to class today.</summary>
internal sealed class Pupil
{
    public string Id = string.Empty, Name = string.Empty, Asset = string.Empty, HatId = string.Empty;
    public int Lift;
    public long Owner;

    /// <summary>In front of their house, on the farm.</summary>
    public Point Door = Outside;

    /// <summary>If somebody took them there, since when they have been in class.</summary>
    public int Since;

    /// <summary>Somebody came for them.</summary>
    public bool IsGone;

    /// <summary>Which cushion is theirs.</summary>
    public int Seat;

    internal static readonly Point Outside = new(-1, -1);

    private List<SchoolLeg>? _day;
    private Kid? _kid;
    private Hat? _hat;

    internal bool IsGrandchild => Id.StartsWith("grand/", StringComparison.Ordinal);

    internal Hat? Hat => HatId.Length == 0 ? null : _hat ??= ItemRegistry.Create(HatId, allowNull: true) as Hat;

    /// <summary>Who they are on this screen.</summary>
    internal Kid Kid
    {
        get
        {
            if (_kid != null && (_kid.Own == null || _kid.Own.currentLocation != null))
                return _kid;
            if (!IsGrandchild && ChildhoodModule.Find(Id) is { } child && ChildhoodModule.IsOf(child, Game1.player))
                return _kid = Kid.Of(child);
            Farmer elder = Game1.GetPlayer(Owner) ?? Game1.MasterPlayer;
            if (IsGrandchild && FamilyLife.Mine(elder).FirstOrDefault(each => "grand/" + each.ChildNpcId == Id) is { } parent && Kid.Of(elder, parent) is { } grandchild)
                return _kid = grandchild;
            return _kid = Kid.Guest(Id, elder, Little.Of(Name, Asset, Lift));
        }
    }

    internal List<SchoolLeg> Day(SchoolHours hours) => _day ??= SchoolWay.For(this, hours);

    internal SchoolLeg? LegAt(SchoolHours hours, float now) => IsGone ? null : Day(hours).FirstOrDefault(leg => now >= leg.From && now < leg.To);

    /// <summary>Whether at this time they are not at home.</summary>
    internal bool IsOut(SchoolHours hours, float now) => !IsGone && Day(hours) is { Count: > 0 } day && now >= day[0].From && now < day[^1].To;

    // ------------------------------------------------------------------ in one line
    private const char Cut = '|';

    private static string Clean(string text) => text.Replace(Cut, ' ').Replace('\n', ' ');

    internal string Line() => string.Join(Cut, Id, Clean(Name), Asset, HatId, Number(Lift), Owner.ToString(CultureInfo.InvariantCulture), Number(Door.X), Number(Door.Y), Number(Since), IsGone ? "1" : "0");

    internal static Pupil? Read(string line, int seat)
    {
        string[] part = line.Split(Cut);
        if (part.Length < 10 || !long.TryParse(part[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long owner))
            return null;
        return new Pupil
        {
            Id = part[0], Name = part[1], Asset = part[2], HatId = part[3], Lift = Whole(part[4]), Owner = owner, Door = new Point(Whole(part[6]), Whole(part[7])), Since = Whole(part[8]), IsGone = part[9] == "1", Seat = seat
        };
    }

    internal static string Number(int one) => one.ToString(CultureInfo.InvariantCulture);

    internal static int Whole(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int one) ? one : 0;
}

/// <summary>
/// The list of today's class. Whoever runs the farm writes it on the farm, where the other players can read it, and takes it away
/// before the day is saved.
/// </summary>
internal sealed class SchoolRoll
{
    internal const string Key = "juxxan3.ValleyBuddies/class";

    internal SchoolHours Hours { get; }
    internal List<Pupil> Pupils { get; } = new();

    internal SchoolRoll(SchoolHours hours) => Hours = hours;

    internal string Line() => string.Join('\n', Pupils.Select(static one => one.Line()).Prepend(string.Join(',', new[]
    {
        Game1.Date.TotalDays, Hours.Start, Hours.End, Hours.Teacher.X, Hours.Teacher.Y, Hours.Walk, Hours.Yard.X, Hours.Yard.Y, Hours.Bye, Hours.Farewell.X, Hours.Farewell.Y
    }.Select(Pupil.Number))));

    internal static SchoolRoll? Read(string text)
    {
        string[] lines = text.Split('\n');
        int[] at = lines[0].Split(',').Select(Pupil.Whole).ToArray();
        if (at.Length < 11 || at[0] != Game1.Date.TotalDays)
            return null;
        var roll = new SchoolRoll(new SchoolHours(at[1], at[2], new Point(at[3], at[4]), at[5], new Point(at[6], at[7]), at[8], new Point(at[9], at[10])));
        for (int i = 1; i < lines.Length; i++)
        {
            if (Pupil.Read(lines[i], i - 1) is { } one)
                roll.Pupils.Add(one);
        }
        return roll;
    }

    /// <summary>All the little ones of the farm who walk and have already had their first day of school.</summary>
    internal static List<Pupil> Everybody()
    {
        var all = new List<Pupil>();
        Farm farm = Game1.getFarm();
        Utility.ForEachLocation(place =>
        {
            if (place is not FarmHouse house)
                return true;
            foreach (Child child in house.characters.OfType<Child>())
            {
                if (!child.IsInvisible && child.Age >= 3 && ChildAlbum.Of(child).Has(ChildAlbum.School))
                    all.Add(Of(child, house, farm));
            }
            return true;
        });
        if (!FamilyLife.IsOn)
            return all;
        foreach (Farmer elder in Game1.getAllFarmers())
        {
            foreach (GrownChildProfile parent in FamilyLife.Mine(elder))
            {
                if (Kid.Of(elder, parent) is { } kid && Grandchildren.GoesToSchool(kid))
                    all.Add(new Pupil { Id = kid.Id, Name = kid.Name, Asset = kid.Look.Asset, Lift = kid.Look.Lift, Owner = elder.UniqueMultiplayerID });
            }
        }
        return all;
    }

    internal static Pupil Of(Child child, FarmHouse house, Farm farm)
    {
        Point door = farm.GetMainFarmHouseEntry();
        if (house is Cabin && farm.buildings.FirstOrDefault(each => ReferenceEquals(each.GetIndoors(), house)) is { } cabin)
            door = cabin.getPointForHumanDoor() + new Point(0, 1);
        Little look = Little.Of(child);
        return new Pupil { Id = child.Name, Name = child.displayName, Asset = look.Asset, Lift = look.Lift, HatId = child.hat.Value?.QualifiedItemId ?? string.Empty, Owner = child.idOfParent.Value, Door = door };
    }
}

/// <summary>The ways of the pupils: from their door to their cushion, to the river and back home. Each one is looked for once a day.</summary>
internal static class SchoolWay
{
    private static readonly Point[] Ways = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
    private static readonly Dictionary<(string Place, Point From, Point To), Point[]?> Known = new();

    /// <summary>The cushion that is always empty, and beside it.</summary>
    private static readonly Point[] Seats = { new(1, 3), new(-1, 3), new(2, 3), new(0, 4), new(3, 2), new(-2, 2), new(1, 5), new(-1, 5) };

    internal static void Forget() => Known.Clear();

    internal static Point SeatOf(Pupil who, SchoolHours hours) => hours.Teacher + Seats[who.Seat % Seats.Length];

    /// <summary>On that cushion of the library nobody ever sits; the others bring their own.</summary>
    internal static bool NeedsCushion(Pupil who) => who.Seat % Seats.Length != 0;

    internal static List<SchoolLeg> For(Pupil who, SchoolHours hours)
    {
        var day = new List<SchoolLeg>();
        GameLocation farm = Game1.getFarm(), town = Game1.getLocationFromName("Town"), stop = Game1.getLocationFromName("BusStop"), library = Game1.getLocationFromName(SchoolHours.Library);
        if (town == null || stop == null || library == null)
            return day;
        // brothers and sisters walk one behind the other
        float later = who.Seat * 1.1f, clock = (who.Since > 0 ? SchoolHours.Minutes(who.Since) : hours.Leave) + later;

        Point toTown = stop.getWarpPointTo("Town"), toLibrary = town.getWarpPointTo(SchoolHours.Library), toStop = town.getWarpPointTo("BusStop"), seat = SeatOf(who, hours);
        Point inTown = stop.getWarpPointTarget(toTown), inLibrary = town.getWarpPointTarget(toLibrary);
        Warp? gate = who.Door == Pupil.Outside ? null : farm.warps.Where(static warp => warp.TargetName == "BusStop").OrderBy(warp => Math.Abs(warp.X - who.Door.X) + Math.Abs(warp.Y - who.Door.Y)).FirstOrDefault();
        Point inStop = gate != null ? new Point(gate.TargetX, gate.TargetY) : new Point(12, 23);
        Point[]? yard = gate == null ? null : Find(farm, who.Door, new Point(gate.X, gate.Y)), road = Find(stop, inStop, toTown), hall = Find(library, inLibrary, seat);

        if (who.Since <= 0)
        {
            if (gate != null)
                Walk("Farm", yard, 14f);
            Walk("BusStop", road, 25f);
            Walk("Town", Find(town, inTown, toLibrary), 100f);
            Walk(SchoolHours.Library, hall, 14f);
        }
        float end = SchoolHours.Minutes(hours.End) + later;
        if (clock >= end)
            return who.Since > 0 ? day : new List<SchoolLeg>();
        day.Add(new SchoolLeg(SchoolHours.Library, SchoolStep.Class, clock, end, new[] { seat }, 0));
        clock = end;
        Walk(SchoolHours.Library, Back(hall), 14f);

        Point from = toLibrary + new Point(0, 1);
        if (hours.HasYard)
        {
            Point spot = hours.Yard + new Point(-2 + who.Seat % 3, 1 + who.Seat / 3);
            Walk("Town", Find(town, from, spot), 20f);
            float until = Math.Max(clock, SchoolHours.Minutes(hours.HasFarewell ? hours.Walk : hours.End + 200) + later);
            day.Add(new SchoolLeg("Town", SchoolStep.Plays, clock, until, new[] { spot }));
            (clock, from) = (until, spot);
            if (hours.HasFarewell)
            {
                Point corner = hours.Farewell + new Point(1 + who.Seat % 2, 1 + who.Seat / 2);
                Walk("Town", Find(town, from, corner), 60f);
                day.Add(new SchoolLeg("Town", SchoolStep.SaysBye, clock, clock + 9f, new[] { corner }, 3));
                (clock, from) = (clock + 9f, corner);
            }
        }
        Walk("Town", Find(town, from, toStop), 45f);
        Walk("BusStop", Back(road), 25f);
        if (gate != null)
            Walk("Farm", Back(yard), 14f);
        return day;

        // where there is no way the time goes by all the same, only that nobody sees them
        void Walk(string place, Point[]? way, float otherwise)
        {
            float until = clock + (way is { Length: > 1 } ? (way.Length - 1) / SchoolLeg.Pace : otherwise);
            day.Add(new SchoolLeg(way is { Length: > 1 } ? place : string.Empty, SchoolStep.Walks, clock, until, way ?? new[] { Point.Zero }));
            clock = until;
        }
    }

    private static Point[]? Back(Point[]? way) => way?.Reverse().ToArray();

    private static Point[]? Find(GameLocation place, Point from, Point to)
    {
        var key = (place.NameOrUniqueName, from, to);
        if (!Known.TryGetValue(key, out Point[]? way))
            Known[key] = way = place is Farm ? Through(place, from, to) : PathFindController.findPathForNPCSchedules(from, to, place, 30000, null)?.ToArray();
        return way;
    }

    /// <summary>What it costs to walk there, 0 where nobody can. A floor that somebody has laid is there to be walked on, and a child hops over what is small.</summary>
    private static int StepsFor(GameLocation place, Point tile)
    {
        bool hasThing = place.objects.TryGetValue(tile.ToVector2(), out StardewValley.Object? thing);
        if (hasThing && thing is Fence { isGate.Value: true })
            return 3;
        if (KidPuppet.IsFree(place, tile))
            return place.terrainFeatures.TryGetValue(tile.ToVector2(), out TerrainFeature? ground) && ground is Flooring ? 2 : 3;
        if (hasThing)
            return IsSmall(thing!) ? 12 : 0;
        // the gates of the farm are closed to neighbors and animals, not to whoever lives here
        return place.doesTileHaveProperty(tile.X, tile.Y, "NPCBarrier", "Back") != null && place.isTilePassable(tile.ToVector2())
            && !place.IsTileOccupiedBy(tile.ToVector2(), CollisionMask.All & ~CollisionMask.Characters & ~CollisionMask.Farmers) ? 3 : 0;
    }

    internal static bool IsSmall(StardewValley.Object thing) => thing.IsWeeds() || thing.IsTwig() || thing.IsBreakableStone();

    /// <summary>A way that goes around whatever the player has put there. A closed gate is no trouble for a child.</summary>
    internal static Point[]? Through(GameLocation place, Point from, Point to, int most = 9000)
    {
        var open = new PriorityQueue<Point, int>();
        var price = new Dictionary<Point, int> { [from] = 0 };
        var came = new Dictionary<Point, Point>();
        var free = new Dictionary<Point, int>();
        open.Enqueue(from, 0);
        while (most-- > 0 && open.TryDequeue(out Point at, out _))
        {
            if (at == to)
            {
                var way = new List<Point> { at };
                while (came.TryGetValue(at, out Point before))
                    way.Add(at = before);
                way.Reverse();
                return way.ToArray();
            }
            foreach (Point step in Ways)
            {
                Point near = at + step;
                if (!free.TryGetValue(near, out int steps))
                    free[near] = steps = near == to ? 3 : StepsFor(place, near);
                if (steps == 0)
                    continue;
                int cost = price[at] + steps;
                if (price.TryGetValue(near, out int old) && old <= cost)
                    continue;
                (price[near], came[near]) = (cost, at);
                open.Enqueue(near, cost + 2 * (Math.Abs(near.X - to.X) + Math.Abs(near.Y - to.Y)));
            }
        }
        return null;
    }
}
