using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// Where a player has been walking: crumbs left on the ground every few steps. Whoever follows them always finds good ground,
/// because the player has just stepped on it, and never needs to look for a path.
/// </summary>
internal sealed class Trail
{
    private const int Length = 80;
    private const float Spacing = 18f;

    private readonly Vector2[] _crumbs = new Vector2[Length];
    private int _head, _count;
    private GameLocation? _place;
    private ulong _tick;

    /// <summary>The middle of the feet of the player.</summary>
    internal Vector2 Feet { get; private set; }

    /// <summary>How the player moves, in pixels per tick, without the jolts.</summary>
    internal Vector2 Velocity { get; private set; }

    internal float Speed { get; private set; }

    /// <summary>Where the player is going, as a direction of length one. It stays when the player stops.</summary>
    internal Vector2 Heading { get; private set; } = new(0f, 1f);

    /// <summary>Since when the player has not moved.</summary>
    internal ulong StillSince { get; private set; }

    /// <summary>Since when the player has been in this place, and where they came in.</summary>
    internal ulong ArrivedAt { get; private set; }

    internal Vector2 Entrance { get; private set; }

    /// <summary>Until when it is better not to be underfoot: there is a tool swinging.</summary>
    internal ulong BusyUntil { get; private set; }

    internal int Crumbs => _count;

    /// <summary>A crumb, 0 being the newest.</summary>
    internal Vector2 Crumb(int back) => _crumbs[(_head - 1 - back + Length * 2) % Length];

    /// <summary>The point of the trail this far behind the player, following every turn.</summary>
    internal Vector2 Behind(float distance)
    {
        Vector2 from = Feet;
        for (int i = 0; i < _count; i++)
        {
            Vector2 crumb = Crumb(i);
            float step = Vector2.Distance(from, crumb);
            if (step >= distance && step > 0.01f)
                return Vector2.Lerp(from, crumb, distance / step);
            distance -= step;
            from = crumb;
        }
        return from;
    }

    // ------------------------------------------------------------------ one trail per player
    private static readonly Dictionary<long, Trail> Trails = new();

    internal static Trail Of(Farmer who, ulong tick)
    {
        if (!Trails.TryGetValue(who.UniqueMultiplayerID, out Trail? trail))
            Trails[who.UniqueMultiplayerID] = trail = new Trail();
        if (trail._tick != tick)
            trail.Step(who, tick);
        return trail;
    }

    internal static void Forget() => Trails.Clear();

    /// <summary>The middle of the feet of anybody, without losing the fractions of a pixel.</summary>
    internal static Vector2 FeetOf(Character who)
    {
        Rectangle box = who.GetBoundingBox();
        Vector2 at = who.Position;
        return new Vector2(box.X + box.Width / 2f + (at.X - (int)at.X), box.Y + box.Height / 2f + (at.Y - (int)at.Y));
    }

    private void Step(Farmer who, ulong tick)
    {
        Vector2 feet = FeetOf(who);
        float ticks = Math.Clamp(tick - _tick, 1UL, 30UL);
        bool elsewhere = !ReferenceEquals(who.currentLocation, _place);
        _tick = tick;
        // another player's place arrives before their exact spot does: for a moment they slide in from where they stood on the old map
        float jolt = who.IsLocalPlayer ? 200f : Math.Min(200f, 48f * ticks);
        if (elsewhere || Vector2.DistanceSquared(feet, Feet) > jolt * jolt)
        {
            _place = who.currentLocation;
            _head = _count = 0;
            Velocity = Vector2.Zero;
            Speed = 0f;
            Heading = WayOf(who.FacingDirection);
            Entrance = feet;
            ArrivedAt = StillSince = tick;
        }

        Vector2 raw = elsewhere ? Vector2.Zero : (feet - Feet) / ticks;
        if (raw.LengthSquared() > 40f * 40f)
            raw = Vector2.Zero;
        Feet = feet;
        Velocity += (raw - Velocity) * 0.22f;
        Speed = Velocity.Length();
        if (raw.LengthSquared() > 0.04f)
            StillSince = tick;
        if (Speed > 0.9f)
        {
            Vector2 turned = Heading + (Velocity / Speed - Heading) * 0.16f;
            float size = turned.Length();
            // half a turn in one go has no middle: take the new way
            Heading = size < 0.15f ? Velocity / Speed : turned / size;
        }
        if (who.UsingTool || who.usingSlingshot)
            BusyUntil = tick + 210;

        if (_count == 0 || Vector2.DistanceSquared(feet, Crumb(0)) >= Spacing * Spacing)
        {
            _crumbs[_head] = feet;
            _head = (_head + 1) % Length;
            _count = Math.Min(_count + 1, Length);
        }
    }

    internal static Vector2 WayOf(int facing) => facing switch { 0 => new Vector2(0f, -1f), 1 => new Vector2(1f, 0f), 3 => new Vector2(-1f, 0f), _ => new Vector2(0f, 1f) };
}
