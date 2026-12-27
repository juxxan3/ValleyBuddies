using System;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What planes and karts leave behind them: smoke, petals, bubbles, sparks.</summary>
internal static class Wake
{
    private const int None = 0, Puffs = 1, Smoke = 2, Petals = 3, Bubbles = 4, Leaves = 5, Sparks = 6, Magic = 7;

    private static readonly int[] Bow = { Dyes.Red, Dyes.Orange, Dyes.Gold, Dyes.Green, Dyes.Blue, Dyes.Violet };

    /// <summary>How each trail goes away: how fast it falls, how much it swells, how large it is in tiles and whether it is a puff of cloud.</summary>
    internal readonly record struct Kind(float Fall, float Grow, float Size, bool Ball);

    public static Kind KindOf(int trail) => trail switch
    {
        Puffs => new(-0.2f, 1.9f, 0.34f, true),
        Petals => new(1.3f, 0f, 0.16f, false),
        Bubbles => new(-1.4f, 0.5f, 0.17f, false),
        Leaves => new(1.7f, 0f, 0.18f, false),
        Sparks => new(3.4f, 0f, 0.13f, false),
        Magic => new(-0.3f, 0f, 0.15f, false),
        _ => new(-0.1f, 1.7f, 0.24f, false)
    };

    /// <summary>The color of the next piece of a trail.</summary>
    /// <param name="dice">From 0 to 1.</param>
    public static uint ToneOf(int trail, int smoke, float clock, float dice) => trail switch
    {
        Puffs => Dyes.Of(Dyes.Cloud, dice < 0.5f ? 5 : 4),
        Smoke => Dyes.Of(smoke, dice < 0.6f ? 4 : 5),
        Petals => Dyes.Of(dice < 0.8f ? Dyes.Pink : Dyes.White, dice < 0.4f ? 4 : 5),
        Bubbles => Dyes.Of(dice < 0.7f ? Dyes.Blue : Dyes.White, 5),
        Leaves => Dyes.Of(dice < 0.4f ? Dyes.Leaf : dice < 0.7f ? Dyes.Orange : Dyes.Gold, 3),
        Sparks => Dyes.Of(dice < 0.6f ? Dyes.Gold : Dyes.Fire, 5),
        Magic => Dyes.Of(dice < 0.7f ? Dyes.Violet : Dyes.Pink, dice < 0.35f ? 5 : 4),
        // the rainbow has a color for each moment
        _ => Dyes.Of(Bow[(int)(clock * 3.2f) % Bow.Length], 4)
    };

    /// <summary>The trail of a plane: from the tips of its wings, first one and then the other.</summary>
    /// <param name="span">How long each piece lasts, in seconds.</param>
    public static void Leave(Motes motes, VoxelModel model, in Pose pose, float dt, float span, float clock)
    {
        if (model.Trail == None || model.Tips.Length == 0 || motes.Any > dt * 46f)
            return;
        One(motes, model, pose.On(model.Tips[motes.Any < 0.5f ? 0 : model.Tips.Length - 1]), Vector3.Zero, span, clock);
    }

    /// <param name="blow">The wind that carries it, for what stands still.</param>
    public static void One(Motes motes, VoxelModel model, Vector3 at, Vector3 blow, float span, float clock)
    {
        if (model.Trail == None)
            return;
        Kind kind = KindOf(model.Trail);
        var way = new Vector3(motes.Both, motes.Both, motes.Both * 0.6f) * 0.5f;
        uint color = kind.Ball ? 255u - (uint)(motes.Any * 40f) : ToneOf(model.Trail, model.Smoke, clock, motes.Any);
        motes.Add(at + way * 0.2f, blow + way, span * (0.7f + motes.Any * 0.5f), kind.Size * (0.8f + motes.Any * 0.5f), color, kind.Fall, kind.Grow, kind.Ball);
    }
}
