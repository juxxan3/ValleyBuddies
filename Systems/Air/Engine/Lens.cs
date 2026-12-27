using System;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>
/// Where the valley is looked at from. Distances are in tiles and heights go up; heading 0 looks north and grows towards the east.
/// </summary>
internal readonly struct Lens
{
    /// <summary>In an image this wide, a whole turn of the horizon measures <see cref="Round"/> pixels.</summary>
    public const float Usual = 640f, Round = 2560f;

    public readonly float X, Y, High, Heading, Pitch, Roll, Focal;
    public readonly float AheadX, AheadY, SideX, SideY, SinPitch, CosPitch, SinRoll, CosRoll;
    public readonly int Wide, Tall;

    /// <summary>
    /// How much taller than wide everything is painted: 1 as always. The maps of the game are drawn as if they were seen from high up
    /// and with the ground and the walls just as tall: that is a pitch of 45 degrees and a stretch of <see cref="Upright"/>.
    /// </summary>
    public readonly float Stretch;

    /// <summary>How many times nearer things seem to be through this lens; never less than 1.</summary>
    public readonly float Nearer;

    public const float Upright = 1.41421356f;

    public Lens(float x, float y, float high, float heading, float pitch, float roll, int wide, int tall, float zoom = 1f, float stretch = 1f)
    {
        X = x;
        Y = y;
        High = high;
        Heading = heading;
        Pitch = pitch;
        Roll = roll;
        Wide = wide;
        Tall = tall;
        Stretch = stretch;
        Focal = Round / MathF.Tau * wide / Usual * zoom;
        Nearer = MathF.Max(1f, Focal / (Round / MathF.Tau * tall / 400f));
        (AheadX, SideX) = MathF.SinCos(heading);
        AheadY = -SideX;
        SideY = AheadX;
        (SinPitch, CosPitch) = MathF.SinCos(pitch);
        (SinRoll, CosRoll) = MathF.SinCos(roll);
    }

    /// <summary>Where a point falls before the image is tilted, from its center, and how far it is.</summary>
    public bool See(float x, float y, float high, out float u, out float v, out float z)
    {
        float dx = x - X, dy = y - Y, up = high - High;
        float ahead = dx * AheadX + dy * AheadY, side = dx * SideX + dy * SideY;
        z = ahead * CosPitch - up * SinPitch;
        if (z < 0.4f)
        {
            u = v = 0f;
            return false;
        }
        u = Focal * side / z;
        v = Focal * Stretch * (-ahead * SinPitch - up * CosPitch) / z;
        return true;
    }

    /// <summary>From the image before it is tilted to the real one, from its corner.</summary>
    public Vector2 Tilt(float u, float v) => new(Wide / 2f + u * CosRoll - v * SinRoll, Tall / 2f + u * SinRoll + v * CosRoll);

    /// <summary>The pixel where a point of the valley falls, and how far it is; null when it is behind.</summary>
    public Vector3? Spot(float x, float y, float high) => See(x, y, high, out float u, out float v, out float z) ? new Vector3(Tilt(u, v), z) : null;

    /// <summary>The other way round: the point at a height of the valley that is under a pixel; null when there is only sky there.</summary>
    public Vector2? Ground(float px, float py, float high)
    {
        float a = px - Wide / 2f, b = py - Tall / 2f, u = (a * CosRoll + b * SinRoll) / Focal, v = (b * CosRoll - a * SinRoll) / (Focal * Stretch), down = SinPitch + v * CosPitch;
        if (down < 0.02f || High <= high)
            return null;
        float far = (High - high) / down, ahead = (CosPitch - v * SinPitch) * far, side = u * far;
        return new Vector2(X + ahead * AheadX + side * SideX, Y + ahead * AheadY + side * SideY);
    }
}
