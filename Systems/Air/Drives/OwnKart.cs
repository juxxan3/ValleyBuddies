using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Ground;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>The kart of a farmer: its colors, its horn and how good its pieces are.</summary>
internal readonly record struct Cart(Paint Paint, int Horn, int Tune = 0);

/// <summary>Where a kart waits, in tiles, and to where it looks.</summary>
internal readonly record struct Stall(string Place, Vector2 At, float Heading);

/// <summary>
/// The kart that each farmer can have, where it is now and who is driving it. Everything is written on the farmer, so the other
/// players know it too. While everybody sleeps the cloud takes it home.
/// </summary>
internal static class OwnKart
{
    public const int Price = 150_000;

    private const string Mine = "juxxan.valleybuddies/", CartKey = Mine + "Kart", AtKey = Mine + "KartAt", DriveKey = Mine + "KartDrives";

    /// <summary>To how many sides a kart can look on the map.</summary>
    public const int Sides = 16;

    /// <summary>The horns that there are: what one hears, and how high.</summary>
    public static readonly (string Name, string Cue, int Pitch)[] Horns =
    {
        ("bell", "jingleBell", 1200), ("duck", "Duck", 1200), ("hen", "cluck", 1200), ("goat", "goat", 1200), ("parrot", "parrot_squawk", 1200), ("dog", "dog_bark", 1400), ("flute", "flute", 1600)
    };

    private static readonly Dictionary<string, Cart> Told = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Stall> Known = new(StringComparer.Ordinal);

    public static Paint Fresh => new(Dyes.Red, Dyes.Cream);

    // ------------------------------------------------------------------ what each farmer has
    public static Cart? Of(Farmer who)
    {
        if (!who.modData.TryGetValue(CartKey, out string? text) || text.Length == 0)
            return null;
        if (Told.TryGetValue(text, out Cart known))
            return known;
        string[] part = text.Split(',');
        int Read(int k, int usual, int many) => part.Length > k && int.TryParse(part[k], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0 && value < many ? value : usual;
        if (Told.Count > 60)
            Told.Clear();
        return Told[text] = new Cart(new Paint(Read(0, Fresh.Main, Dyes.Count), Read(1, Fresh.Trim, Dyes.Count), Paint.Clean(Fleet.Number(part, 3))), Read(2, 0, Horns.Length), Tuning.Clean(Fleet.Number(part, 4)));
    }

    public static void Keep(Farmer who, Cart cart) => who.modData[CartKey] = string.Create(CultureInfo.InvariantCulture, $"{cart.Paint.Main},{cart.Paint.Trim},{cart.Horn},{cart.Paint.Extra},{cart.Tune}");

    /// <summary>For testing: as if it had never been bought.</summary>
    public static void Clear(Farmer who)
    {
        who.modData.Remove(CartKey);
        TakeHome(who);
    }

    // ------------------------------------------------------------------ where it is
    /// <summary>Where the kart of somebody was left today; nothing when it is at home, or when they are in it.</summary>
    public static Stall? LeftAt(Farmer who)
    {
        if (!who.modData.TryGetValue(AtKey, out string? text) || text.Length == 0)
            return null;
        if (Known.TryGetValue(text, out Stall known))
            return known;
        string[] part = text.Split('|');
        if (part.Length != 4 || !float.TryParse(part[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.TryParse(part[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
            || !float.TryParse(part[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float heading))
            return null;
        if (Known.Count > 60)
            Known.Clear();
        return Known[text] = new Stall(part[0], new Vector2(x, y), heading);
    }

    public static void Leave(Farmer who, Stall stall) => who.modData[AtKey] = string.Create(CultureInfo.InvariantCulture, $"{stall.Place}|{stall.At.X:0.##}|{stall.At.Y:0.##}|{MathHelper.WrapAngle(stall.Heading):0.##}");

    /// <summary>While everybody sleeps, the cloud takes it home.</summary>
    public static void TakeHome(Farmer who)
    {
        who.modData.Remove(AtKey);
        who.modData.Remove(DriveKey);
    }

    /// <summary>Where the kart of somebody waits now: where they left it, or at home if there is a home for it.</summary>
    public static Stall? Where(Farmer who) => Of(who) == null || Driving(who) != null ? null : LeftAt(who) ?? HomeOf(who);

    /// <summary>The place of a farmer before the garage, or beside the hangar: one next to the other, in the same order for everybody.</summary>
    public static Stall? HomeOf(Farmer who)
    {
        if (Garage.Yard is not { } yard)
            return null;
        int place = 0;
        foreach (Farmer other in Game1.getOnlineFarmers())
        {
            if (other.UniqueMultiplayerID < who.UniqueMultiplayerID && Of(other) != null)
                place++;
        }
        int aside = (place + 1) / 2 * (place % 2 == 0 ? 1 : -1);
        return yard with { At = yard.At + new Vector2(aside * 1.9f, 0f) };
    }

    // ------------------------------------------------------------------ who drives
    /// <summary>To which of the sides somebody is driving right now, on this computer or on another; nothing when they are not.</summary>
    public static int? Driving(Farmer who) => who.modData.TryGetValue(DriveKey, out string? text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int side) ? side : null;

    /// <summary>Tells everybody that somebody drives, and to where. It is only written when it changes.</summary>
    public static void Drive(Farmer who, float heading)
    {
        int side = SideOf(heading);
        if (Driving(who) != side)
            who.modData[DriveKey] = side.ToString(CultureInfo.InvariantCulture);
    }

    public static void Stop(Farmer who) => who.modData.Remove(DriveKey);

    public static int SideOf(float heading) => ((int)MathF.Round(heading / MathF.Tau * Sides) % Sides + Sides) % Sides;

    public static float HeadingOf(int side) => side * MathF.Tau / Sides;

    /// <summary>The point of the ground on which somebody in a kart is.</summary>
    public static Vector2 SpotOf(Farmer who) => (who.Position + Seat) / 64f;

    /// <summary>From the corner of a farmer to where they stand, in pixels.</summary>
    public static readonly Vector2 Seat = new(32f, 16f);
}
