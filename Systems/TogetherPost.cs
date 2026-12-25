using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace ValleyBuddies.Systems;

/// <summary>
/// Short notes between the players of a farm. Only the host moves the companions and keeps what they live, so whatever the
/// others have to see (a thought, a wish, a star) is told to them here.
/// </summary>
internal static class TogetherPost
{
    private const string Prefix = "Together.";

    private static IModHelper _helper = null!;
    private static IMonitor _monitor = null!;
    private static string[] _address = Array.Empty<string>();
    private static readonly Dictionary<string, Action<ModMessageReceivedEventArgs>> Readers = new(StringComparer.Ordinal);

    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        _address = new[] { helper.ModRegistry.ModID };
        helper.Events.Multiplayer.ModMessageReceived += OnReceived;
    }

    /// <summary>Whether all the people of the farm play with this mod, so they can be sent a picture that only it has.</summary>
    internal static bool EverybodyHasThisMod
    {
        get
        {
            foreach (IMultiplayerPeer peer in _helper.Multiplayer.GetConnectedPlayers())
            {
                if (!peer.IsSplitScreen && peer.GetMod(_address[0]) == null)
                    return false;
            }
            return true;
        }
    }

    /// <summary>What to do with a kind of note: who sent it, and the note.</summary>
    internal static void On<T>(string kind, Action<long, T> read) where T : notnull => Readers[Prefix + kind] = e => read(e.FromPlayerID, e.ReadAs<T>());

    /// <summary>Sends a note to one player, or to everybody.</summary>
    internal static void Send<T>(string kind, T note, long to = 0) where T : notnull
    {
        if (Context.IsWorldReady && Context.IsMultiplayer)
            _helper.Multiplayer.SendMessage(note, Prefix + kind, _address, to == 0 ? null : new[] { to });
    }

    private static void OnReceived(object? sender, ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != _address[0] || !Readers.TryGetValue(e.Type, out var read))
            return;
        try
        {
            read(e);
        }
        catch (Exception ex)
        {
            _monitor.Log($"A note from another player could not be read ({e.Type}): {ex.Message}", LogLevel.Trace);
        }
    }
}
