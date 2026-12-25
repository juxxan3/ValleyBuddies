using System;
using System.Collections.Generic;
using StardewValley;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// The way somebody walks. It comes from who they are in the game's own data (their age, manners, shyness and mood), so
/// neighbors from any other mod have theirs too, and a small personal touch taken from their name.
/// </summary>
internal sealed class Gait
{
    /// <summary>How many steps they take for the same distance: short legs take more.</summary>
    internal float Cadence { get; private init; } = 1f;

    /// <summary>The fastest they run, in pixels per tick.</summary>
    internal float Legs { get; private init; } = 7.6f;

    /// <summary>How quickly they start and stop.</summary>
    internal float Spring { get; private init; } = 0.42f;

    /// <summary>The side they like to walk on: 1 is the right hand of somebody who walks up.</summary>
    internal int Side { get; private init; } = 1;

    /// <summary>Pixels added to the space they leave between you.</summary>
    internal float Space { get; private init; }

    /// <summary>How much they stop to look at things, 1 being normal.</summary>
    internal float Curiosity { get; private init; } = 1f;

    /// <summary>Whether they skip and hop when they run.</summary>
    internal bool Hops { get; private init; }

    private static readonly Dictionary<string, Gait> Known = new(StringComparer.Ordinal);

    internal static Gait Of(NPC who)
    {
        if (Known.TryGetValue(who.Name, out Gait? gait))
            return gait;

        int touch = 0;
        foreach (char c in who.Name)
            touch = (touch * 31 + c) & 0xFFFF;
        float own = (touch % 100) / 100f;                       // from 0 to 1, always the same for the same person
        bool child = who.Age == NPC.child, teen = who.Age == NPC.teen;
        bool shy = who.SocialAnxiety == NPC.shy, outgoing = who.SocialAnxiety == NPC.outgoing;
        bool rude = who.Manners == NPC.rude;
        bool bright = who.Optimism == NPC.positive, gloomy = who.Optimism == NPC.negative;

        gait = new Gait
        {
            Cadence = (child ? 1.35f : teen ? 1.1f : 0.94f) + (own - 0.5f) * 0.12f,
            Legs = (child ? 7.2f : teen ? 8.2f : 7.6f) + (own - 0.5f) * 0.6f,
            Spring = child ? 0.6f : bright ? 0.5f : gloomy ? 0.32f : 0.42f,
            Side = (touch & 1) == 0 ? 1 : -1,
            Space = (shy ? 8f : 0f) + (rude ? 6f : 0f) - (outgoing ? 2f : 0f),
            Curiosity = (child ? 1.8f : 1f) * (bright ? 1.25f : 1f) * (gloomy ? 0.7f : 1f) * (0.8f + own * 0.4f),
            Hops = child || (bright && teen)
        };
        Known[who.Name] = gait;
        return gait;
    }

    internal static void Forget() => Known.Clear();
}
