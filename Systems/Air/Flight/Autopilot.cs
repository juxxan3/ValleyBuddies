using System;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>Whoever goes along can also fly: calmly, over everything, straight to where the farmer has said.</summary>
internal static class Autopilot
{
    /// <param name="goal">Where to go, in tiles of the sky.</param>
    /// <param name="over">The height of the highest thing that there is on the way.</param>
    /// <param name="cruise">How high whoever flies likes to go.</param>
    public static Stick Steer(Flyer me, Vector2 goal, float over, float cruise)
    {
        float dx = goal.X - me.At.X, dy = goal.Y - me.At.Y, away = MathF.Sqrt(dx * dx + dy * dy);
        float off = MathHelper.WrapAngle(MathF.Atan2(dx, -dy) - me.Heading);
        // near the end it comes down little by little, and slower if it still has to turn
        float high = MathF.Max(over + 5f, MathHelper.Lerp(over + 7f, cruise, Math.Clamp((away - 24f) / 60f, 0f, 1f)));
        float turn = Math.Clamp(off * 1.5f, -0.85f, 0.85f), rise = Math.Clamp((high - me.At.Z) * 0.11f, -0.55f, 0.75f);
        return new Stick(turn, rise, false, away < 34f || MathF.Abs(off) > 1.5f && away < 60f);
    }
}
