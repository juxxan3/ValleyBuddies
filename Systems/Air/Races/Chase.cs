using System;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// The eye that goes behind a kart, and that can go up until what is seen is the map of always. On the way the world stands only in a
/// ring around whoever drives. A race and somebody who just drives through the valley see it in the same way.
/// </summary>
internal sealed class Chase
{
    /// <summary>How long it takes to go from behind the kart to the map of always, in seconds.</summary>
    private const float FoldTime = 1.8f;

    /// <summary>How far behind the kart one looks from, and with what slope.</summary>
    public const float Behind = 6.2f, Slope = 0.24f;

    /// <summary>The colors of the drops that jump where the world is painted again.</summary>
    private static readonly int[] Paints = { Dyes.Red, Dyes.Gold, Dyes.Blue, Dyes.Teal, Dyes.Pink, Dyes.Green, Dyes.Violet, Dyes.Orange };

    /// <summary>The ground on which it drives. When the place is painted again, it is another one.</summary>
    public Island Island;

    /// <summary>It is seen as the map of always, or on the way to it: from 0 to 1.</summary>
    public float Flat { get; private set; }

    /// <summary>How flat whoever plays wants it. They can leave it halfway, with the world standing only around them.</summary>
    public float Aim;

    /// <summary>To where one looks when it is from behind the kart.</summary>
    public float Eye { get; private set; }

    /// <summary>Where the kart is, in the tiles of the place.</summary>
    private Vector2 _at;
    private float _base, _level, _away = Behind, _smoke;

    public Chase(Island island, Vector2 at, float heading, float flat = 0f)
    {
        (Island, _at, Eye) = (island, at, heading);
        Flat = Aim = flat;
        _base = MathF.Round(Eye / MathF.Tau) * MathF.Tau;
        _level = Mine;
    }

    /// <summary>The kart has moved.</summary>
    /// <returns>The part of the ground over which the edge of the ring has gone, from where to where, seen from the kart.</returns>
    public (float Low, float Top) Step(float dt, Vector2 at, float heading, Motes motes)
    {
        _at = at;
        // on the way up a slope the map rises with whoever climbs, but softly
        _level = Flat <= 0f ? Mine : _level + (Mine - _level) * Flyer.Ease(dt, 3.5f);
        float before = Ring.Radius;
        Flat = Math.Clamp(Flat + Math.Clamp(Aim - Flat, -dt / FoldTime, dt / FoldTime), 0f, 1f);
        Swell ring = Ring;
        if (ring.Radius != before)
            Spill(ring, motes);
        if (Flat is 0f or 1f)
            _base = MathF.Round(Eye / MathF.Tau) * MathF.Tau;
        Eye += MathHelper.WrapAngle(heading - Eye) * Flyer.Ease(dt, 4.6f);
        float room = Room();
        _away += (room - _away) * Flyer.Ease(dt, room < _away ? 14f : 2.2f);
        return (MathF.Min(before, ring.Radius), MathF.Max(before, ring.Radius));
    }

    // ------------------------------------------------------------------ the ground
    /// <summary>
    /// The world stands in a ring around the farmer, that is larger the closer they are to look from behind the kart. With nothing in
    /// between, it is the map of always at one end and the whole valley at the other.
    /// </summary>
    public Swell Ring
    {
        get
        {
            if (Flat is <= 0f or >= 1f)
                return default;
            float open = 1f - Flat, near = open * open, radius = 130f * near + 420f * near * near * near;
            return new Swell(new Vector2(Island.X + _at.X, Island.Y + _at.Y), radius, radius + 60f * Grain.Smooth(0f, 0.17f, open));
        }
    }

    /// <summary>How high the ground under the farmer is.</summary>
    private float Mine => Island.HighAt(Island.X + _at.X, Island.Y + _at.Y);

    /// <summary>At which height the map lies: at that of the farmer, so the valley folds around them and they stay where they are.</summary>
    private float Level => Flat >= 1f ? MathF.Round(_level * 16f) / 16f : _level;

    /// <summary>How high the ground is in the image: as the map of always everything is just as high.</summary>
    private float GroundAt(Vector2 at)
    {
        if (Flat >= 1f)
            return Level;
        float x = Island.X + at.X, y = Island.Y + at.Y, high = Island.HighAt(x, y);
        if (Flat <= 0f)
            return high;
        // the painter cuts the ground at some lines, and between them it is flat
        Swell ring = Ring;
        float i = Island.X + MathF.Floor(at.X / Swell.Fine) * Swell.Fine, j = Island.Y + MathF.Floor(at.Y / Swell.Fine) * Swell.Fine, u = (x - i) / Swell.Fine, v = (y - j) / Swell.Fine;
        float north = MathHelper.Lerp(ring.KeepAt(i, j), ring.KeepAt(i + Swell.Fine, j), u), south = MathHelper.Lerp(ring.KeepAt(i, j + Swell.Fine), ring.KeepAt(i + Swell.Fine, j + Swell.Fine), u);
        return Painter.Lay(high, Level, MathHelper.Lerp(north, south, v));
    }

    /// <summary>A point of the place, in the sky.</summary>
    public Vector3 SpotOf(Vector2 at, float high) => new(Island.X + at.X, Island.Y + at.Y, GroundAt(at) + high);

    /// <summary>Where the color comes back, some drops of paint jump.</summary>
    private void Spill(in Swell ring, Motes motes)
    {
        float wet = ring.Radius - ring.Wide * 0.72f;
        if (wet is < 0.6f or > 36f)
            return;
        for (int k = 0; k < 7; k++)
        {
            (float sin, float cos) = MathF.SinCos(motes.Any * MathF.Tau);
            Vector2 at = _at + new Vector2(sin, cos) * (wet + motes.Both);
            if (at.X < 0f || at.Y < 0f || at.X >= Island.Cols || at.Y >= Island.Rows)
                continue;
            motes.Add(SpotOf(at, 0.3f), new Vector3(sin * 1.6f, cos * 1.6f, 4.5f + motes.Any * 3.5f), 0.8f, 0.15f + motes.Any * 0.12f, Dyes.Of(Paints[(int)(motes.Any * 0.999f * Paints.Length)], 4), fall: 12f);
        }
    }

    // ------------------------------------------------------------------ the karts
    public Pose PoseOf(Racer racer)
    {
        // as the map of always, each of its dots is one of the drawing: nothing may stand between two of them
        Vector2 at = Flat >= 1f ? new Vector2(MathF.Round(racer.At.X * 16f) / 16f, MathF.Round(racer.At.Y * 16f) / 16f) : racer.At;
        return new Pose(SpotOf(at, racer.High), racer.Nose, ClimbAt(at, racer.Heading) + (racer.Push > 0f ? 0.05f : 0f), racer.Lean);
    }

    /// <summary>How much a kart looks up on the slope where it is.</summary>
    public float ClimbAt(Vector2 at, float heading)
    {
        if (Flat >= 0.5f)
            return 0f;
        var ahead = new Vector2(MathF.Sin(heading), -MathF.Cos(heading)) * 0.6f;
        return Math.Clamp(MathF.Atan2(GroundAt(at + ahead) - GroundAt(at - ahead), 1.2f), -0.5f, 0.5f);
    }

    /// <summary>Whether it is time for some more dust.</summary>
    public bool IsDusty(float dt)
    {
        _smoke += dt;
        if (_smoke < 0.04f)
            return false;
        _smoke = 0f;
        return true;
    }

    /// <summary>Dust from the wheels, sparks from whoever slides and small clouds from whoever has got a push.</summary>
    public void Dust(Racer racer, Motes motes, float clock)
    {
        Pose pose = PoseOf(racer);
        if (racer.Dizzy > 0f)
        {
            // the stars of whoever has slipped
            (float sin, float cos) = MathF.SinCos(clock * 11f);
            motes.Add(pose.At + new Vector3(sin * 0.6f, cos * 0.6f, 1.6f), new Vector3(0f, 0f, 0.3f), 0.42f, 0.13f, Dyes.Of(Dyes.Gold, 5));
            motes.Add(pose.At + new Vector3(-sin * 0.6f, -cos * 0.6f, 1.6f), new Vector3(0f, 0f, 0.3f), 0.42f, 0.1f, Dyes.Of(Dyes.White, 5));
        }
        if (racer.Speed < 3f || racer.Ride > 0f)
            return;
        Vector3 back = pose.On(racer.Kart.Tips[motes.Any < 0.5f ? 0 : 1]);
        Wake.One(motes, racer.Kart, back, Vector3.Zero, 0.9f, clock);
        if (racer.Push > 0f)
            motes.Puff(back, 1, 0.6f, 0.34f);
        else if (racer.Slide != 0f && racer.Charge >= Racer.Small)
            motes.Add(back, new Vector3(motes.Both, motes.Both, 1.6f + motes.Any), 0.32f, 0.13f, Dyes.Of(racer.Charge >= Racer.Big ? Dyes.Gold : Dyes.Blue, 5), fall: 6f);
        else if (racer.Slide != 0f || motes.Any < 0.3f)
        {
            uint[] small = Island.Ground[Island.Levels - 1];
            int tile = (int)racer.At.Y * Island.Cols + (int)racer.At.X;
            uint dust = (uint)tile < small.Length ? Ink.Mix(small[tile], 0xffffffffu, 90) : 0xffffffffu;
            for (int k = 0; k < 2; k++)
                motes.Add(back + new Vector3(motes.Both, motes.Both, 0f) * 0.12f, new Vector3(motes.Both * 0.6f, motes.Both * 0.6f, 0.5f + motes.Any * 0.5f), 0.3f + motes.Any * 0.3f, 0.09f, dust, fall: 0.9f, grow: 0.6f);
        }
    }

    // ------------------------------------------------------------------ the eye
    /// <summary>How far behind one can look from without putting the eye inside a house.</summary>
    private float Room()
    {
        var ahead = new Vector2(MathF.Sin(Eye), -MathF.Cos(Eye));
        float ground = Mine;
        for (float far = 1.6f; far <= Behind; far += 0.4f)
        {
            Vector2 at = _at - ahead * far;
            if (Island.TopAt(Island.X + at.X, Island.Y + at.Y) > ground + 1.5f + far * 0.25f)
                return MathF.Max(1.8f, far - 0.6f);
        }
        return Behind;
    }

    /// <summary>To where one looks: behind the kart, to where it goes; as the map of always, to the north.</summary>
    public float Turned => MathHelper.Lerp(Eye, _base, Flat * Flat * (3f - 2f * Flat));

    /// <summary>From behind the kart to the map of always: while one rises, houses and hills lie down until they are their own drawing.</summary>
    public Lens Look(FlightView view)
    {
        float s = Flat, t = s * s * (3f - 2f * s), turn = Turned, near = _away;
        float pitch = MathHelper.Lerp(Slope + (Behind - near) * 0.07f, MathF.PI / 4f, t), stretch = MathHelper.Lerp(1f, Lens.Upright, t);
        float focal = Lens.Round / MathF.Tau * view.Size.Tall / 400f;
        float size = MathF.Exp(MathHelper.Lerp(MathF.Log(focal / near), MathF.Log(Island.T), t)), away = MathF.Exp(MathHelper.Lerp(MathF.Log(near), MathF.Log(8000f), t * t));
        var at = new Vector3(Island.X + _at.X, Island.Y + _at.Y, MathHelper.Lerp(Level, Mine, Grain.Smooth(0.02f, 0.3f, 1f - s)) + MathHelper.Lerp(1.25f, 0f, t));
        (float sin, float cos) = MathF.SinCos(pitch);
        var eye = new Vector3(at.X - MathF.Sin(turn) * cos * away, at.Y + MathF.Cos(turn) * cos * away, at.Z + sin * away);
        if (s >= 1f)
            (eye.X, eye.Y) = (MathF.Round(eye.X * 16f) / 16f, MathF.Round(eye.Y * 16f) / 16f);
        return view.Look(eye, turn, pitch, 0f, size * away / focal, stretch);
    }

    /// <summary>Tells the image how the ground lies in it, and whom it follows.</summary>
    /// <returns>How far the kart is from the eye.</returns>
    public float Lay(Scene scene, in Lens lens)
    {
        (scene.Fold, scene.Level, scene.Swell) = (Flat >= 1f ? 1f : 0f, Level, Ring);
        scene.Air = 1f - Grain.Smooth(0f, 0.5f, Flat);
        if (Flat > 0.1f)
            scene.Clouds.Clear();
        Vector3 here = SpotOf(_at, 0.4f);
        scene.Follow = here;
        return lens.Spot(here.X, here.Y, here.Z)?.Z ?? 0f;
    }

    /// <summary>How close to the lens somebody else comes apart: whoever is right behind the kart does not cover it.</summary>
    /// <param name="mine">How far the kart is from the eye.</param>
    public float NearFor(Vector2 at, in Lens lens, float mine)
    {
        if (mine > Behind + 1f)                                         // from high above nobody covers anybody
            return 0f;
        Vector2 apart = at - _at;
        return mine + 0.6f - MathF.Max(0f, MathF.Abs(apart.X * lens.SideX + apart.Y * lens.SideY) - 0.9f) * 4f;
    }
}
