using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Games;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The birds of each place: seagulls where there is sea, parrots in the jungle, crows over the fields and bats at night. They go
/// around in a flock, and they scatter when somebody comes too near.
/// </summary>
internal sealed class Flocks
{
    /// <param name="Back">The color of the body and of the inner half of its wings, and <paramref name="Tip"/> of the outer one.</param>
    /// <param name="Beat">How fast it flaps.</param>
    /// <param name="Span">Half of its wings, in tiles.</param>
    private readonly record struct Bird(uint Back, uint Tip, float Beat, float Span, int Many, string Voice);

    private const float Sight = 95f, Scare = 9f;

    private readonly Dictionary<Haven, float> _fright = new();
    private readonly Dictionary<Haven, Vector3> _at = new();

    /// <summary>Whether a flock has just been scattered.</summary>
    public bool Scattered { get; private set; }

    private static Bird? Of(Haven haven, SkyMood mood, int season)
    {
        if (mood is SkyMood.Storm or SkyMood.Rain or SkyMood.Murk)
            return null;                                        // with rain they stay at home
        string name = haven.Plot.Name;
        if (mood == SkyMood.Night)
            return new Bird(Dyes.Of(Dyes.Night, 1), Dyes.Of(Dyes.Violet, 1), 17f, 0.42f, 6, "batFlap");
        if (haven.Plot.Region == "GingerIsland" || name.StartsWith("Island", StringComparison.Ordinal))
            return new Bird(Dyes.Of(Dyes.Red, 3), Dyes.Of(Dyes.Blue, 3), 12f, 0.46f, 5, "parrot");
        if (name == "Desert")
            return new Bird(Dyes.Of(Dyes.Dark, 1), Dyes.Of(Dyes.Iron, 1), 4f, 0.85f, 3, "crow");
        if (haven.Read is { Done: true } read && Wet(read.Wet) > 0.3f)
            return new Bird(Dyes.Of(Dyes.White, 4), Dyes.Of(Dyes.Iron, 3), 7f, 0.62f, 7, "seagulls");
        if (season == (int)Season.Winter)
            return null;                                        // they have gone south
        return name.Contains("Forest", StringComparison.Ordinal) || name.Contains("Mountain", StringComparison.Ordinal) || name.Contains("Woods", StringComparison.Ordinal)
            ? new Bird(Dyes.Of(Dyes.Blue, 3), Dyes.Of(Dyes.Night, 2), 14f, 0.4f, 9, "leafrustle")
            : new Bird(Dyes.Of(Dyes.Night, 1), Dyes.Of(Dyes.Iron, 1), 9f, 0.5f, 6, "crow");
    }

    private static float Wet(bool[] wet)
    {
        int much = 0;
        for (int k = 0; k < wet.Length; k += 7)
            much += wet[k] ? 7 : 0;
        return much / (float)Math.Max(1, wet.Length);
    }

    /// <summary>What birds a place has does not change during a flight, except with the light.</summary>
    private readonly Dictionary<Haven, (SkyMood Mood, Bird? Bird)> _known = new();

    private Bird? BirdOf(Haven haven, SkyMood mood)
    {
        if (_known.TryGetValue(haven, out var known) && known.Mood == mood)
            return known.Bird;
        Bird? bird = Of(haven, mood, Atlas.Today(haven.Plot.Name) is { } place ? (int)place.GetSeason() : 1);
        _known[haven] = (mood, bird);
        return bird;
    }

    public void Step(Trip trip, float dt)
    {
        Scattered = false;
        foreach (Haven haven in trip.Sky.All)
        {
            if (haven.Shown is not { } island || haven.Plot.Away(trip.Plane.At.X, trip.Plane.At.Y) > Sight)
            {
                _at.Remove(haven);
                continue;
            }
            // a wide turn around the place, never two in the same direction nor at the same height
            float seed = Grain.Dice(haven.Plot.Cols, haven.Plot.Rows + 17), way = seed > 0.5f ? 1f : -1f, turn = trip.Clock * (0.13f + seed * 0.05f) * way + seed * 40f;
            (float s, float c) = MathF.SinCos(turn);
            float x = haven.Plot.Middle.X + s * MathF.Max(12f, haven.Plot.Cols * 0.3f), y = haven.Plot.Middle.Y - c * MathF.Max(9f, haven.Plot.Rows * 0.26f), high = island.TopAt(x, y) + 6f + seed * 5f;
            if (_at.TryGetValue(haven, out Vector3 before))
                high = before.Z + (high - before.Z) * Flyer.Ease(dt, 0.7f);
            var at = new Vector3(x, y, high);
            _at[haven] = at;
            float fright = _fright.GetValueOrDefault(haven);
            if (fright < 0.3f && Vector3.Distance(at, trip.Plane.At) < Scare && BirdOf(haven, trip.Heavens.Mood) is { } bird)
            {
                fright = 1f;
                Scattered = true;
                SeasonGame.Say(bird.Voice, 1200, 0.55f);
            }
            _fright[haven] = MathF.Max(0f, fright - dt * 0.17f);
        }
    }

    public void Gather(Trip trip, Scene scene)
    {
        foreach ((Haven haven, Vector3 middle) in _at)
        {
            if (Vector3.Distance(middle, new Vector3(scene.Lens.X, scene.Lens.Y, scene.Lens.High)) > Sight || BirdOf(haven, trip.Heavens.Mood) is not { } bird)
                continue;
            float seed = Grain.Dice(haven.Plot.Cols, haven.Plot.Rows + 17), way = seed > 0.5f ? 1f : -1f, turn = trip.Clock * (0.13f + seed * 0.05f) * way + seed * 40f, fright = _fright.GetValueOrDefault(haven);
            float heading = turn + MathHelper.PiOver2 * way, wide = 1f + fright * fright * 5f;
            (float s, float c) = MathF.SinCos(heading);
            for (int k = 0; k < bird.Many; k++)
            {
                // in an arrow, the first one ahead; and nobody keeps the line perfectly
                int row = (k + 1) / 2, side = (k & 1) == 0 ? 1 : -1;
                float across = side * row * 1.15f + MathF.Sin(trip.Clock * 0.9f + k * 2.1f) * 0.25f, back = row * 1.05f + MathF.Sin(trip.Clock * 0.7f + k * 1.7f) * 0.3f;
                float lost = fright * (Grain.Dice(k, 71) - 0.35f) * 7f;
                Vector3 at = middle + new Vector3(c * across - s * back, s * across + c * back, 0f) * wide + new Vector3(Grain.Dice(k, 5) - 0.5f, Grain.Dice(5, k) - 0.5f, 0f) * (fright * 12f) + new Vector3(0f, 0f, MathF.Sin(trip.Clock * 1.1f + k) * 0.3f + lost);
                Draw(bird, at, heading + (Grain.Dice(k, 9) - 0.5f) * fright * 3f, trip.Clock * bird.Beat * (1f + fright) + k * 1.9f, scene);
            }
        }
    }

    /// <summary>Ten dots: the body, the head and the two wings, that go up and down.</summary>
    private static void Draw(in Bird bird, Vector3 at, float heading, float beat, Scene scene)
    {
        (float s, float c) = MathF.SinCos(heading);
        var ahead = new Vector3(s, -c, 0f);
        var side = new Vector3(c, s, 0f);
        float flap = MathF.Sin(beat), size = bird.Span * 0.3f;
        Motes.Speck(scene.Lens, at, size * 1.15f, bird.Back, scene.Dots);
        Motes.Speck(scene.Lens, at + ahead * size, size * 0.9f, bird.Back, scene.Dots);
        Motes.Speck(scene.Lens, at - ahead * size, size * 0.8f, bird.Tip, scene.Dots);
        for (int k = 1; k <= 3; k++)
        {
            // the hand of the wing bends more than the arm
            float out_ = bird.Span * k / 3f, up = flap * out_ * (0.5f + k * 0.14f);
            uint color = k < 3 ? bird.Back : bird.Tip;
            Vector3 bend = new Vector3(0f, 0f, up) - ahead * (k == 3 ? size * 0.7f : 0f);
            Motes.Speck(scene.Lens, at + side * out_ + bend, size, color, scene.Dots);
            Motes.Speck(scene.Lens, at - side * out_ + bend, size, color, scene.Dots);
        }
    }
}
