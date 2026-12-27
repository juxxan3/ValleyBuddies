using System;
using System.Collections.Generic;
using System.Globalization;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>Where a plane waits in a place: on the boards of its strip or, when somebody came before, on a cloud that is tied over them.</summary>
/// <param name="Aside">How far it is from the middle, to the right, in tiles.</param>
/// <param name="Rise">How high its cloud is over the ground, in tiles; on the boards there is no cloud, and it is zero.</param>
internal readonly record struct Berth(float Aside, float Rise)
{
    public bool Floats => Rise > 0f;
}

/// <summary>
/// The planes that wait in each place. On a strip there is room for one, and on a post for none: for all the others the cloud
/// with the hat brings a smaller cloud and ties it with a rope. Whoever arrives chooses once, and nobody has to move later.
/// </summary>
internal static class Berths
{
    private const string PlaneKey = "juxxan.valleybuddies/PlaneAt", BerthKey = "juxxan.valleybuddies/PlaneBerth";

    /// <summary>How high the cloud of a post is, in tiles; and how much there is between a plane and the cloud over it, and to its side.</summary>
    public const float High = 3.9f;
    private const float Gap = 1.7f, Side = 2.6f;

    private static readonly List<Farmer> Found = new();
    private static readonly Dictionary<string, Berth> Told = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, float> Heights = new(StringComparer.Ordinal);

    /// <summary>The place where a farmer left the plane today, or nothing when it is at home.</summary>
    public static string? PlaneAt(Farmer who) => who.modData.TryGetValue(PlaneKey, out string? place) && place.Length > 0 ? place : null;

    public static void Leave(Farmer who, Strip strip, Berth berth)
    {
        if (strip.Hangar != null)
        {
            TakeHome(who);
            return;
        }
        who.modData[PlaneKey] = strip.Place;
        who.modData[BerthKey] = string.Create(CultureInfo.InvariantCulture, $"{berth.Aside:0.##},{berth.Rise:0.##}");
    }

    /// <summary>While everybody sleeps, the cloud takes the planes home.</summary>
    public static void TakeHome(Farmer who)
    {
        who.modData.Remove(PlaneKey);
        who.modData.Remove(BerthKey);
    }

    /// <summary>Whoever has a plane waiting in a place. The list is always the same one, and it only lasts until the next time.</summary>
    public static List<Farmer> At(string place)
    {
        Found.Clear();
        foreach (Farmer who in Game1.getOnlineFarmers())
        {
            if (string.Equals(PlaneAt(who), place, StringComparison.OrdinalIgnoreCase) && !FlightHost.IsFlying(who) && Fleet.Current(who) != null)
                Found.Add(who);
        }
        return Found;
    }

    /// <summary>On which cloud the plane of a farmer waits.</summary>
    public static Berth Of(Farmer who)
    {
        if (!who.modData.TryGetValue(BerthKey, out string? text) || text.Length == 0)
            return default;
        if (Told.TryGetValue(text, out Berth known))
            return known;
        string[] part = text.Split(',');
        Berth berth = part.Length == 2 && float.TryParse(part[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float aside) && float.TryParse(part[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float rise)
            ? new Berth(aside, rise) : default;
        if (Told.Count > 60)
            Told.Clear();
        return Told[text] = berth;
    }

    /// <summary>Where the plane of a farmer is in that place or, when it is somewhere else, where the cloud would put it.</summary>
    public static Berth In(Strip strip, Farmer who) =>
        strip.Hangar == null && string.Equals(PlaneAt(who), strip.Place, StringComparison.OrdinalIgnoreCase) ? Of(who) : Free(strip, who);

    /// <summary>Where there is room for one more: at the bottom if nobody is there, and if not over all the others.</summary>
    public static Berth Free(Strip strip, Farmer me)
    {
        if (strip.Hangar != null)
            return default;
        int many = 0;
        float top = 0f, low = float.MaxValue;
        foreach (Farmer who in At(strip.Place))
        {
            if (who.UniqueMultiplayerID == me.UniqueMultiplayerID || Fleet.Current(who) is not { } theirs)
                continue;
            float rise = Of(who).Rise;
            many++;
            top = MathF.Max(top, rise + TallOf(theirs.Plane, theirs.Paint));
            low = MathF.Min(low, rise);
        }
        if (many == 0 || Fleet.Current(me) is { } mine && low - strip.First.Rise > TallOf(mine.Plane, mine.Paint) + Gap)
            return strip.First;
        return new Berth(many % 2 == 1 ? Side : -Side, MathF.Round((top + Gap) * 10f) / 10f);
    }

    /// <summary>From the ground to the highest point of a plane, in tiles.</summary>
    private static float TallOf(Plane plane, Paint paint)
    {
        if (Heights.TryGetValue(plane.Id, out float known))
            return known;
        VoxelModel model = plane.Model(paint);
        float top = 0f;
        foreach (VoxelModel.Cube cube in model.Body)
            top = MathF.Max(top, cube.Y);
        return Heights[plane.Id] = (top + model.Legs) / Island.T;
    }
}
