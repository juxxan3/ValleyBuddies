using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>The little things that float in the air: puffs, leaves, splashes, sparks. There is room for so many; then the oldest ones are used again.</summary>
internal sealed class Motes
{
    private struct Mote
    {
        public Vector3 At, Fly;
        public float Life, Span, Size, Fall, Grow;
        public uint Color;
        public bool Ball;
    }

    private readonly Mote[] _all = new Mote[700];
    private readonly Random _dice = new(7);
    private int _next;

    public float Any => _dice.NextSingle();

    /// <summary>From -1 to 1.</summary>
    public float Both => _dice.NextSingle() * 2f - 1f;

    /// <param name="fall">How it falls, in tiles for each second of every second.</param>
    /// <param name="grow">How much it swells before it goes, as smoke does.</param>
    /// <param name="ball">It is a round puff of cloud, and its color is only how much light it gets.</param>
    public void Add(Vector3 at, Vector3 fly, float span, float size, uint color, float fall = 0f, float grow = 0f, bool ball = false)
    {
        _all[_next] = new Mote { At = at, Fly = fly, Life = span, Span = span, Size = size, Color = color, Fall = fall, Grow = grow, Ball = ball };
        _next = (_next + 1) % _all.Length;
    }

    /// <summary>A handful that goes everywhere.</summary>
    public void Burst(Vector3 at, int count, float speed, float span, float size, ReadOnlySpan<uint> colors, float fall = 5f, float grow = 0f, float flat = 1f)
    {
        for (int k = 0; k < count; k++)
        {
            var way = new Vector3(Both, Both, Both * flat);
            Add(at + way * 0.4f, way * speed, span * (0.6f + Any * 0.6f), size * (0.6f + Any * 0.8f), colors[(int)(Any * 0.999f * colors.Length)], fall, grow);
        }
    }

    /// <summary>Puffs of cloud that swell while they go.</summary>
    public void Puff(Vector3 at, int count, float speed, float size)
    {
        for (int k = 0; k < count; k++)
        {
            var way = new Vector3(Both, Both, Both * 0.35f);
            Add(at + way * 0.4f, way * speed, 0.55f + Any * 0.55f, size * (0.7f + Any * 0.9f), 255u - (uint)(Any * 40f), fall: -0.4f, grow: 1.5f, ball: true);
        }
    }

    public void Step(float dt)
    {
        for (int k = 0; k < _all.Length; k++)
        {
            ref Mote m = ref _all[k];
            if (m.Life <= 0f)
                continue;
            m.Life -= dt;
            m.Fly.Z -= m.Fall * dt;
            m.Fly *= 1f - dt * 1.1f;
            m.At += m.Fly * dt;
        }
    }

    public void Draw(in Lens lens, List<Dot> dots)
    {
        foreach (ref readonly Mote m in _all.AsSpan())
        {
            if (m.Life <= 0f)
                continue;
            float age = 1f - m.Life / m.Span;
            Speck(lens, m.At, m.Size * (1f + m.Grow * age) * MathF.Min(1f, m.Life / m.Span * 2.4f), m.Color, dots, most: m.Ball ? 22f : 14f, ball: m.Ball);
        }
    }

    /// <summary>A dot of the sky, with its size in tiles.</summary>
    /// <param name="least">The smallest it can be in the image, in dots of it; and <paramref name="most"/>, the largest.</param>
    public static void Speck(in Lens lens, Vector3 at, float size, uint color, List<Dot> dots, bool edge = false, float least = 1f, float most = 5f, bool ball = false, byte lit = Dot.Dim)
    {
        if (!lens.See(at.X, at.Y, at.Z, out float u, out float v, out float z) || z < 1.2f)
            return;
        float times = lens.Wide / Lens.Usual, side = MathF.Min(size * lens.Focal / z, most * times);
        if (side < 0.35f)
            return;
        Vector2 spot = lens.Tilt(u, v);
        if (spot.X >= -side && spot.Y >= -side && spot.X <= lens.Wide + side && spot.Y <= lens.Tall + side)
            dots.Add(new Dot(spot.X, spot.Y, z, MathF.Max(least, side), color, edge, ball, lit));
    }
}

/// <summary>What the wind of each season carries, around whoever looks. It is also what shows how fast one goes.</summary>
internal enum AirKind { Petals, Seeds, Leaves, Flakes, Rain, Snow, Fireflies, Sand }

internal static class Breeze
{
    private const float Box = 36f;

    /// <summary>How long a drop of rain is, in tiles, and of how many dots it is made.</summary>
    private const float Drop = 0.62f;
    private const int Links = 14;

    public static void Draw(AirKind kind, in Lens lens, float time, List<Dot> dots)
    {
        // of all that there are around, only one of every fifteen is in sight
        int count = kind switch { AirKind.Rain => 1000, AirKind.Snow => 640, AirKind.Flakes => 110, AirKind.Sand => 160, _ => 80 };
        float fall = kind switch { AirKind.Rain => 21f, AirKind.Snow => 2.4f, AirKind.Flakes => 1.5f, AirKind.Fireflies => 0f, _ => 0.9f };
        float blow = kind == AirKind.Sand ? 9f : kind == AirKind.Rain ? 2f : 0f;
        for (int k = 0; k < count; k++)
        {
            float a = Grain.Dice(k, 41), b = Grain.Dice(k, 43), c = Grain.Dice(k, 47);
            var at = new Vector3(
                Wrap(a * Box + time * blow + (kind == AirKind.Rain ? 0f : MathF.Sin(time * 0.7f + k) * 1.2f), lens.X),
                Wrap(b * Box + (kind == AirKind.Rain ? 0f : MathF.Cos(time * 0.5f + k * 1.3f) * 1.2f), lens.Y),
                Wrap(c * Box - time * fall, lens.High));
            uint color = kind switch
            {
                AirKind.Rain => k % 3 == 0 ? Dyes.Of(Dyes.Blue, 5) : Dyes.Of(Dyes.Cool, 4),
                AirKind.Snow or AirKind.Flakes => Dyes.Of(Dyes.White, 5),
                AirKind.Seeds => Dyes.Of(Dyes.White, 4),
                AirKind.Leaves => Dyes.Of(k % 3 == 0 ? Dyes.Red : k % 3 == 1 ? Dyes.Orange : Dyes.Gold, 3),
                AirKind.Fireflies => Dyes.Of(Dyes.Gold, k % 4 == (int)(time * 1.4f) % 4 ? 5 : 3),
                AirKind.Sand => Dyes.Of(Dyes.Cream, 3 + k % 2),
                _ => Dyes.Of(Dyes.Pink, 4 + k % 2)
            };
            if (kind != AirKind.Rain)
            {
                Motes.Speck(lens, at, kind == AirKind.Snow ? 0.16f : kind == AirKind.Sand ? 0.08f : 0.13f, color, dots, lit: kind == AirKind.Fireflies ? byte.MaxValue : Dot.Dim);
                continue;
            }
            // a drop is a thread: as many dots as it needs to have no holes
            if (!lens.See(at.X, at.Y, at.Z, out float u, out float v, out float z) || z < 3.4f)
                continue;
            Vector2 foot = lens.Tilt(u, v);
            float reach = Drop * lens.Focal / z;
            if (foot.X < -reach || foot.X > lens.Wide + reach || foot.Y < 0f || foot.Y > lens.Tall + reach)
                continue;
            for (int n = 0; n < Links; n++)
                Motes.Speck(lens, at + new Vector3(-0.095f, 0f, 1f) * (Drop / Links * n), Drop / Links * 1.05f, color, dots);
        }
    }

    /// <summary>The same spot inside the box that goes with whoever looks.</summary>
    private static float Wrap(float value, float around)
    {
        float off = (value - around) % Box;
        if (off < -Box / 2f)
            off += Box;
        else if (off > Box / 2f)
            off -= Box;
        return around + off;
    }
}
