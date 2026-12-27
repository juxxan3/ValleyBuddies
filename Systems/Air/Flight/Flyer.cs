using System;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What somebody asks of a plane in an instant.</summary>
/// <param name="Turn">From -1, to the left, to 1.</param>
/// <param name="Rise">From -1, down, to 1.</param>
/// <param name="Blow">It spends the wind that it keeps.</param>
/// <param name="Slow">There is no hurry: something down there is worth a look.</param>
/// <param name="Twirl">Starts a barrel roll.</param>
internal readonly record struct Stick(float Turn, float Rise, bool Blow = false, bool Slow = false, bool Twirl = false);

/// <summary>
/// A plane in the air. It leans to turn, wins when it goes down and loses when it climbs: just what it needs to feel like a
/// plane without being hard.
/// </summary>
internal sealed class Flyer
{
    /// <summary>How high it can go, and how long a barrel roll lasts.</summary>
    public const float Ceiling = 62f, Whirl = 0.68f;

    private const float Lean = 0.94f, Nose = 0.62f;

    private float _hop;                                     // a push upwards after touching something

    public Flyer(Plane plane, VoxelModel model)
    {
        (Plane, Model) = (plane, model);
        Speed = plane.Pace * 0.5f;
        Wind = 0.6f;
    }

    public Plane Plane { get; }

    public VoxelModel Model { get; }

    public Vector3 At { get; set; }

    public float Heading { get; set; }

    public float Pitch { get; private set; }

    public float Roll { get; private set; }

    public float Speed { get; set; }

    /// <summary>The wind it keeps, from 0 to 1.</summary>
    public float Wind { get; set; }

    public bool Blowing { get; private set; }

    /// <summary>How far the propellers have turned.</summary>
    public float Prop { get; private set; }

    /// <summary>What is left of a barrel roll.</summary>
    public float Spin { get; private set; }

    /// <summary>For how long a ring of a race still pushes it, or the wind holds it because it missed one.</summary>
    public float Push { get; set; }
    public float Drag { get; set; }

    private int _side = 1;

    /// <summary>From its middle to the ground, in tiles.</summary>
    public float Legs => Model.Legs / Island.T;

    public Pose Pose
    {
        get
        {
            float t = 1f - Spin / Whirl, turn = Spin > 0f ? _side * MathF.Tau * (t * t * (3f - 2f * t)) : 0f;
            return new Pose(At, Heading, Pitch, Roll + turn);
        }
    }

    public static float Ease(float dt, float rate) => 1f - MathF.Exp(-dt * rate);

    /// <param name="floor">The height of what is right under it, and a little ahead.</param>
    /// <returns>How much the air has had to hold it: more than zero when it goes over something very closely.</returns>
    public float Step(float dt, in Stick stick, float floor, float time)
    {
        Prop += dt * (22f + Speed);
        if (stick.Twirl && Spin <= 0f)
        {
            Spin = Whirl;
            _side = stick.Turn < -0.12f || MathF.Abs(stick.Turn) <= 0.12f && Roll < 0f ? -1 : 1;
        }
        Blowing = stick.Blow && Wind > 0.01f;
        Wind = Blowing ? MathF.Max(0f, Wind - dt * 0.3f / Plane.Breath) : MathF.Min(1f, Wind + dt * 0.045f);
        Roll += (stick.Turn * Lean - Roll) * Ease(dt, 4.4f);
        Pitch += (stick.Rise * Nose - Pitch) * Ease(dt, 3.8f);
        // slowly it turns in a smaller circle
        float tight = 1.55f * Plane.Turn * MathHelper.Lerp(1.2f, 0.92f, Math.Clamp(Speed / (Plane.Pace * 1.5f), 0f, 1f));
        Heading = MathHelper.WrapAngle(Heading + Roll / Lean * tight * dt);
        (Push, Drag) = (MathF.Max(0f, Push - dt), MathF.Max(0f, Drag - dt));
        float goal = Plane.Pace * (Drag > 0f ? 0.58f : Blowing ? 1.62f : Push > 0f ? 1.4f : stick.Slow ? 0.5f : 1f) * (1f - MathF.Sin(Pitch) * 0.3f);
        Speed += (goal - Speed) * Ease(dt, Blowing || Push > 0f || Drag > 0f ? 2.8f : goal > Speed ? 1.6f : 1.1f);
        _hop *= 1f - Ease(dt, 2.6f);

        float up = MathF.Sin(Pitch) * Speed * (Pitch > 0f ? Plane.Lift : 1f);
        Vector3 to = At + new Vector3(MathF.Sin(Heading) * MathF.Cos(Pitch), -MathF.Cos(Heading) * MathF.Cos(Pitch), 0f) * Speed * dt;
        if (Spin > 0f)
        {
            Spin = MathF.Max(0f, Spin - dt);
            to += new Vector3(MathF.Cos(Heading), MathF.Sin(Heading), 0f) * (_side * 5f * dt);
        }
        to.Z += (up + _hop + MathF.Sin(time * 1.9f) * 0.2f) * dt;

        // close to something, the air holds it; and near the ceiling there is not much air left
        float low = floor + Legs * 0.7f, held = MathF.Max(0f, low + 0.6f - to.Z);
        to.Z += held * Ease(dt, 7f);
        if (to.Z > Ceiling - 8f)
            to.Z -= (to.Z - Ceiling + 8f) * Ease(dt, 0.9f);
        to.Z = Math.Clamp(to.Z, low - 1.4f, Ceiling);
        At = to;
        return held;
    }

    /// <summary>It jumps over something that it has touched. Nothing breaks: the cloud is always underneath.</summary>
    public void Bounce(float over)
    {
        _hop = MathF.Max(_hop, MathF.Max(5f, (over - At.Z) * 3.2f));
        Speed *= 0.6f;
        Pitch = MathF.Max(Pitch, 0.26f);
    }

    /// <summary>Puts it somewhere without flying: when it goes up, when it comes down and when it waits.</summary>
    public void Settle(Vector3 at, float heading, float pitch, float roll, float dt, float spin)
    {
        At = at;
        Heading = heading;
        Pitch += (pitch - Pitch) * Ease(dt, 6f);
        Roll += (roll - Roll) * Ease(dt, 6f);
        Prop += dt * spin;
        Blowing = false;
        Spin = 0f;
    }
}
