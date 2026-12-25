using System;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Games;

/// <summary>A console command to play a game of any season without waiting for it.</summary>
internal static class GameCommands
{
    private const string Usage = "Usage: vb_game <stones | snow | water | leaves | kites | dance | boat> <name> | vb_game here <name> | vb_game keepsakes <name> | vb_game records";

    internal static void Register(IModHelper helper, IMonitor monitor) =>
        helper.ConsoleCommands.Add("vb_game", "The games of the seasons (testing). " + Usage, (_, args) => Run(args, monitor));

    private static void Run(string[] args, IMonitor monitor)
    {
        if (Context.IsWorldReady && args.Length == 1 && args[0] == "records")
        {
            foreach (GameKind kind in Enum.GetValues<GameKind>())
            {
                (int played, int won, int best) = GameHost.RecordOf(Game1.player, kind);
                monitor.Log($"{SeasonGame.KeyOf(kind)}: played {played}, won {won}, best {best}", LogLevel.Info);
            }
            return;
        }
        if (!Context.IsWorldReady || args.Length < 2 || Game1.currentLocation?.getCharacterFromName(args[1]) is not { } who)
        {
            monitor.Log(Usage + " (the neighbor has to be in the same place)", LogLevel.Info);
            return;
        }
        if (args[0] == "keepsakes")
        {
            foreach (GameKind kind in Enum.GetValues<GameKind>())
                GameKeepsakes.Receive(Game1.player, GameKeepsakes.Of(kind, who.Name));
            return;
        }
        if (args[0] == "here")
        {
            monitor.Log("Here: " + string.Join(", ", GameHost.KindsHere(who, Game1.player)), LogLevel.Info);
            return;
        }
        foreach (GameKind kind in Enum.GetValues<GameKind>())
        {
            if (SeasonGame.KeyOf(kind) != args[0])
                continue;
            monitor.Log(GameHost.Start(kind, who) ? "The curtain closes." : "It cannot be played here and now.", LogLevel.Info);
            return;
        }
        monitor.Log(Usage, LogLevel.Info);
    }
}
