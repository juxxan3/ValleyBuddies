using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Walking;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The strings of a companion while they play. The computer of the player who plays says where to go; the one of the host,
/// the only one that can move a neighbor, takes the steps. Nobody else moves them meanwhile.
/// </summary>
internal static class Puppet
{
    /// <summary>Where a companion has to go, for the computers of the other players.</summary>
    public sealed class Order
    {
        public string Who { get; set; } = string.Empty;
        public float X { get; set; }
        public float Y { get; set; }
        public float Speed { get; set; }
        public int Facing { get; set; } = -1;
        public bool AtOnce { get; set; }
        public bool Ends { get; set; }
    }

    private sealed class Strings
    {
        public readonly Stride Stride = new();
        public Order Last = new();
        public ulong Until, Sent;
        public string Place = string.Empty;
    }

    /// <summary>An order is good for this many ticks, so nobody stays still for ever if a player leaves in the middle of a game.</summary>
    private const ulong Lasts = 240, Again = 60;

    private static readonly Dictionary<string, Strings> Held = new(StringComparer.Ordinal);
    private static readonly List<string> Free = new();

    internal static void Initialize() => TogetherPost.On<Order>("GameOrder", (from, note) => Take(note, Game1.GetPlayer(from)?.currentLocation));

    /// <summary>After a game nobody begins another matter at once: ten seconds for its last word and for what they give.</summary>
    private const ulong Rest = 600;

    private static readonly Dictionary<string, ulong> Resting = new(StringComparer.Ordinal);

    /// <summary>Whether somebody is playing, and nothing else has to move them.</summary>
    internal static bool Holds(string who) => Held.TryGetValue(who, out Strings? strings) && ModEntry.CurrentTick < strings.Until;

    /// <summary>Whether somebody has just stopped playing: they already follow, but they do not change the subject yet.</summary>
    internal static bool Rests(string who) => Resting.TryGetValue(who, out ulong until) && ModEntry.CurrentTick < until;

    // ------------------------------------------------------------------ what a game asks for
    /// <summary>They walk there, at this speed, and look this way when they arrive.</summary>
    internal static void Walk(NPC who, Vector2 feet, float speed, int facing = -1) => Tell(new Order { Who = who.Name, X = feet.X, Y = feet.Y, Speed = speed, Facing = facing }, who);

    /// <summary>They are there at once: for behind the curtain.</summary>
    internal static void Put(NPC who, Vector2 feet, int facing) => Tell(new Order { Who = who.Name, X = feet.X, Y = feet.Y, Facing = facing, AtOnce = true }, who);

    /// <summary>They stay where they are, looking this way.</summary>
    internal static void Stay(NPC who, int facing) => Walk(who, Trail.FeetOf(who), 0f, facing);

    /// <summary>While the game goes on, the last thing they were told is still true.</summary>
    internal static void Keep(NPC who)
    {
        if (!Held.TryGetValue(who.Name, out Strings? strings))
        {
            Stay(who, who.FacingDirection);
            return;
        }
        ulong tick = ModEntry.CurrentTick;
        strings.Until = tick + Lasts;
        if (tick < strings.Sent + Again)
            return;
        strings.Sent = tick;
        Order last = strings.Last;
        // sent again, but nobody has to jump to the same place twice
        TogetherPost.Send("GameOrder", new Order { Who = last.Who, X = last.X, Y = last.Y, Speed = last.AtOnce ? 0f : last.Speed, Facing = last.Facing });
    }

    /// <summary>The game is over for them.</summary>
    internal static void Let(NPC who) => Tell(new Order { Who = who.Name, Ends = true }, who);

    private static void Tell(Order order, NPC who)
    {
        ulong tick = ModEntry.CurrentTick;
        bool known = Held.TryGetValue(order.Who, out Strings? strings);
        bool same = known && !order.AtOnce && !order.Ends && !strings!.Last.AtOnce && strings.Last.Facing == order.Facing && MathF.Abs(strings.Last.Speed - order.Speed) < 0.05f
            && MathF.Abs(strings.Last.X - order.X) + MathF.Abs(strings.Last.Y - order.Y) < (Context.IsMainPlayer ? 0.5f : 7f);
        ulong sent = known ? strings!.Sent : 0;
        Take(order, who.currentLocation);
        // the others do not need the same thing sixty times a second
        if (!same || tick >= sent + Again)
        {
            TogetherPost.Send("GameOrder", order);
            sent = tick;
        }
        if (Held.TryGetValue(order.Who, out strings))
            strings.Sent = sent;
    }

    // ------------------------------------------------------------------ what every computer does with it
    private static void Take(Order order, GameLocation? place)
    {
        if (order.Ends)
        {
            Resting[order.Who] = ModEntry.CurrentTick + Rest;
            if (Held.Remove(order.Who, out Strings? old) && Context.IsMainPlayer && Find(order.Who) is { } free)
                old.Stride.Stop(free);
            return;
        }
        if (!Held.TryGetValue(order.Who, out Strings? strings))
            Held[order.Who] = strings = new Strings();
        strings.Last = order;
        strings.Until = ModEntry.CurrentTick + Lasts;
        strings.Place = place?.NameOrUniqueName ?? string.Empty;
        if (!order.AtOnce || !Context.IsMainPlayer || Find(order.Who) is not { } who || who.currentLocation?.NameOrUniqueName != strings.Place)
            return;
        strings.Stride.Stop(who);
        who.Halt();
        Unpin(who);
        who.Position += new Vector2(order.X, order.Y) - Trail.FeetOf(who);
        if (order.Facing >= 0)
            who.faceDirection(order.Facing);
    }

    /// <summary>
    /// Nothing else pulls them. A pause is left to end by itself in the next tick: the game nails them to the ground while it
    /// lasts, and only pulls out the nail when it is the one that sees it end.
    /// </summary>
    private static void Unpin(NPC who)
    {
        who.controller = null;
        who.temporaryController = null;
        if (who.movementPause > 1)
            who.movementPause = 1;
    }

    private static NPC? Find(string who) => Game1.getCharacterFromName(who, mustBeVillager: false);

    internal static void Tick()
    {
        if (Held.Count == 0)
            return;
        ulong tick = ModEntry.CurrentTick;
        foreach ((string name, Strings strings) in Held)
        {
            if (tick >= strings.Until)
                Free.Add(name);
            else if (Context.IsMainPlayer && !Game1.paused && (Context.IsMultiplayer || Game1.activeClickableMenu == null))
                Step(name, strings);
        }
        foreach (string name in Free)
            Held.Remove(name);
        Free.Clear();
    }

    private static void Step(string name, Strings strings)
    {
        if (Find(name) is not { } who || who.currentLocation?.NameOrUniqueName != strings.Place)
            return;
        Order order = strings.Last;
        Unpin(who);
        who.faceTowardFarmerTimer = 0;
        Vector2 way = new Vector2(order.X, order.Y) - Trail.FeetOf(who);
        float far = way.Length();
        if (order.AtOnce || order.Speed <= 0f || far < 3f)
        {
            strings.Stride.Stop(who);
            if (order.Facing >= 0 && who.FacingDirection != order.Facing)
                who.faceDirection(order.Facing);
            return;
        }
        Gait gait = Gait.Of(who);
        strings.Stride.Step(who, who.currentLocation, way / far * Math.Min(order.Speed, 1.2f + far * 0.17f), 0.95f, gait.Cadence, Game1.currentGameTime);
    }

    internal static void Forget()
    {
        Held.Clear();
        Resting.Clear();
    }
}
