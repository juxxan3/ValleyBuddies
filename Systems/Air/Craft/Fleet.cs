// here a plane is something that flies, and not the one of the mathematics
global using Plane = ValleyBuddies.Systems.Air.Craft.Plane;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>One of the planes that can be bought, and how it flies.</summary>
/// <param name="Pace">Tiles in a second when nobody is in a hurry.</param>
/// <param name="Turn">How tight it turns; 1 is the usual.</param>
/// <param name="Lift">How well it climbs.</param>
/// <param name="Breath">How much wind it can keep.</param>
/// <param name="Main">The colors it comes with.</param>
internal sealed record Plane(string Id, int Price, float Pace, float Turn, float Lift, float Breath, int Main, int Trim, string Voice)
{
    /// <summary>How it looks painted like this.</summary>
    public VoxelModel Model(Paint paint) => Airframes.Of(Id, paint);

    public Paint Fresh => new(Main, Trim);
}

/// <summary>The planes of the catalog, and the ones that each farmer has in the hangar.</summary>
internal static class Fleet
{
    private const string PlanesKey = "juxxan.valleybuddies/Planes", CurrentKey = "juxxan.valleybuddies/Plane";

    /// <summary>From the first one to the one that is dreamed of.</summary>
    public static readonly Plane[] All =
    {
        new("stork", 600_000, 13.5f, 1f, 1.1f, 1f, Dyes.Cream, Dyes.Red, "propeller"),
        new("ladybug", 1_000_000, 12.8f, 1.34f, 1.05f, 0.9f, Dyes.Red, Dyes.Iron, "buzz"),
        new("swallow", 1_800_000, 17.2f, 1.2f, 1.12f, 0.95f, Dyes.Night, Dyes.White, "propeller"),
        new("manta", 2_700_000, 15f, 1.08f, 1.4f, 1.6f, Dyes.Teal, Dyes.Cloud, "wind"),
        new("whale", 3_600_000, 11.6f, 0.8f, 0.95f, 2.2f, Dyes.Blue, Dyes.White, "whale"),
        new("star", 6_000_000, 21.5f, 1.12f, 1.3f, 1.25f, Dyes.White, Dyes.Gold, "star")
    };

    /// <summary>The colors that a plane can be painted with.</summary>
    public static readonly int[] Colors =
    {
        Dyes.Cream, Dyes.White, Dyes.Cloud, Dyes.Gold, Dyes.Orange, Dyes.Red, Dyes.Pink, Dyes.Violet, Dyes.Night, Dyes.Blue, Dyes.Teal, Dyes.Green, Dyes.Leaf, Dyes.Clay, Dyes.Wood, Dyes.Iron
    };

    public static Plane Of(string id) => Array.Find(All, each => each.Id == id) ?? All[0];

    // ------------------------------------------------------------------ what each farmer has
    /// <summary>What each text means: it is asked in every image, and it only changes when somebody buys or paints.</summary>
    private static readonly Dictionary<string, IReadOnlyList<(Plane Plane, Paint Paint)>> Told = new();

    /// <summary>The planes of a farmer, with their colors, in the order of the catalog.</summary>
    public static IReadOnlyList<(Plane Plane, Paint Paint)> OwnedBy(Farmer who)
    {
        if (!who.modData.TryGetValue(PlanesKey, out string? all) || all.Length == 0)
            return Array.Empty<(Plane, Paint)>();
        if (Told.TryGetValue(all, out IReadOnlyList<(Plane, Paint)>? known))
            return known;
        if (Told.Count > 60)
            Told.Clear();
        return Told[all] = Understand(all);
    }

    private static List<(Plane, Paint)> Understand(string all)
    {
        var mine = new List<(Plane, Paint)>();
        foreach (Plane plane in All)
        {
            foreach (string one in all.Split(';'))
            {
                string[] part = one.Split(':', ',');
                if (part.Length < 3 || part[0] != plane.Id)
                    continue;
                mine.Add((Tuning.On(plane, Tuning.Clean(Number(part, 4))), new Paint(Color(part[1], plane.Main), Color(part[2], plane.Trim), Paint.Clean(Number(part, 3)))));
                break;
            }
        }
        return mine;
    }

    private static int Color(string text, int usual) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dye) && dye >= 0 && dye < Dyes.Count ? dye : usual;

    /// <summary>One of the numbers of a text; the older ones are shorter.</summary>
    internal static int Number(string[] part, int k) => k < part.Length && int.TryParse(part[k], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    /// <summary>How good the pieces of a plane are, as <see cref="Tuning"/> writes it.</summary>
    public static int TuneOf(Farmer who, string id)
    {
        foreach (string one in who.modData.GetValueOrDefault(PlanesKey, string.Empty).Split(';'))
        {
            string[] part = one.Split(':', ',');
            if (part[0] == id)
                return Tuning.Clean(Number(part, 4));
        }
        return 0;
    }

    public static bool Has(Farmer who, string id) => OwnedBy(who).Any(each => each.Plane.Id == id);

    /// <summary>The one that is ready to fly, if there is any.</summary>
    public static (Plane Plane, Paint Paint)? Current(Farmer who)
    {
        IReadOnlyList<(Plane Plane, Paint Paint)> mine = OwnedBy(who);
        if (mine.Count == 0)
            return null;
        string id = who.modData.GetValueOrDefault(CurrentKey, string.Empty);
        foreach (var each in mine)
        {
            if (each.Plane.Id == id)
                return each;
        }
        return mine[0];
    }

    public static void Choose(Farmer who, string id) => who.modData[CurrentKey] = id;

    /// <summary>A plane that is new here, or an old one with other colors.</summary>
    /// <param name="tune">Its pieces, when they have just been changed; if not, it keeps the ones it has.</param>
    public static void Keep(Farmer who, Plane plane, Paint paint, int? tune = null)
    {
        var mine = OwnedBy(who).Where(each => each.Plane.Id != plane.Id).Append((plane, paint));
        who.modData[PlanesKey] = string.Join(";", mine.Select(each =>
            string.Create(CultureInfo.InvariantCulture, $"{each.Item1.Id}:{each.Item2.Main},{each.Item2.Trim},{each.Item2.Extra},{(each.Item1.Id == plane.Id && tune is { } now ? now : TuneOf(who, each.Item1.Id))}")).ToArray());
    }

    /// <summary>For testing: as if none had ever been bought.</summary>
    public static void Clear(Farmer who)
    {
        who.modData.Remove(PlanesKey);
        who.modData.Remove(CurrentKey);
    }
}
