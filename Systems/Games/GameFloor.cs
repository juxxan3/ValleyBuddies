using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// Where the others are playing. Every game tells the rest of the farm which piece of the map it takes, so that two couples do not
/// dance on the same boards nor one duel crosses another. If there is no other room left, there is a place for everybody.
/// </summary>
internal static class GameFloor
{
    /// <summary>The piece of the map of one player, in tiles. Without a size, it is free again.</summary>
    public sealed class Note
    {
        public string Place { get; set; } = string.Empty;
        public int X { get; set; }
        public int Y { get; set; }
        public int Wide { get; set; }
        public int Tall { get; set; }
    }

    private const ulong Lasts = 900, Again = 300;

    private static readonly Dictionary<long, (string Place, Rectangle Floor, ulong Until, ulong Told)> Taken = new();
    private static readonly List<long> Gone = new();

    internal static void Initialize() => TogetherPost.On<Note>("GameFloor", static (from, note) =>
    {
        if (note.Wide <= 0 || note.Tall <= 0)
            Taken.Remove(from);
        else
            Taken[from] = (note.Place, new Rectangle(note.X, note.Y, note.Wide, note.Tall), ModEntry.CurrentTick + Lasts, 0);
    });

    /// <summary>This game takes its place, and says so. It is said again now and then, for whoever arrives later.</summary>
    internal static void Take(SeasonGame game)
    {
        Rectangle floor = game.Floor;
        long me = game.Me.UniqueMultiplayerID;
        if (floor.IsEmpty || !StardewModdingAPI.Context.IsMultiplayer)
            return;
        string place = game.Place.NameOrUniqueName;
        ulong now = ModEntry.CurrentTick;
        if (Taken.TryGetValue(me, out var mine) && mine.Place == place && mine.Floor == floor && now < mine.Told + Again)
            return;
        Taken[me] = (place, floor, now + Lasts, now);
        TogetherPost.Send("GameFloor", new Note { Place = place, X = floor.X, Y = floor.Y, Wide = floor.Width, Tall = floor.Height });
    }

    internal static void Leave(Farmer me)
    {
        if (Taken.Remove(me.UniqueMultiplayerID))
            TogetherPost.Send("GameFloor", new Note());
    }

    /// <summary>Whether somebody else plays on this map.</summary>
    internal static bool IsShared(GameLocation place)
    {
        foreach (var pair in Taken)
        {
            if (pair.Key != Game1.player.UniqueMultiplayerID && pair.Value.Place == place.NameOrUniqueName)
                return true;
        }
        return false;
    }

    /// <summary>Whether this tile is in the game of somebody else.</summary>
    internal static bool Has(GameLocation place, int x, int y)
    {
        foreach (var pair in Taken)
        {
            if (pair.Key != Game1.player.UniqueMultiplayerID && pair.Value.Place == place.NameOrUniqueName && pair.Value.Floor.Contains(x, y))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Two who began at the same moment may have chosen the same place without knowing. One of them, always the same one, looks
    /// for another behind the curtain.
    /// </summary>
    internal static bool HasToMove(SeasonGame game)
    {
        long me = game.Me.UniqueMultiplayerID;
        Rectangle floor = game.Floor;
        if (floor.IsEmpty)
            return false;
        foreach (var pair in Taken)
        {
            if (pair.Key < me && pair.Value.Place == game.Place.NameOrUniqueName && pair.Value.Floor.Intersects(floor))
                return true;
        }
        return false;
    }

    /// <summary>Whoever lost the connection in the middle of a game does not keep the place for ever.</summary>
    internal static void Tick()
    {
        if (Taken.Count == 0)
            return;
        Gone.Clear();
        foreach (var pair in Taken)
        {
            if (ModEntry.CurrentTick > pair.Value.Until)
                Gone.Add(pair.Key);
        }
        foreach (long who in Gone)
            Taken.Remove(who);
    }

    internal static void Forget() => Taken.Clear();
}
