using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Monsters;

namespace ValleyBuddies.Systems.Duo;

/// <summary>A console command to see the strikes without going down to the mines.</summary>
internal static class DuoCommands
{
    private const string Usage = "Usage: vb_duo fill <name> | strike <name> | show <name> [sky] | names";

    internal static void Register(IModHelper helper, IMonitor monitor) =>
        helper.ConsoleCommands.Add("vb_duo", "The strikes of two (testing). " + Usage, (_, args) => Run(args, monitor));

    private static void Run(string[] args, IMonitor monitor)
    {
        if (args.Length > 0 && args[0] == "names")
        {
            monitor.Log(string.Join(" ", DuoArts.Names), LogLevel.Info);
            return;
        }
        if (!Context.IsWorldReady || args.Length < 2 || Game1.currentLocation?.getCharacterFromName(args[1]) is not { } who)
        {
            monitor.Log(Usage + " (the neighbor has to be in the same place)", LogLevel.Info);
            return;
        }
        switch (args[0])
        {
            case "fill":
                DuoModule.FillNow(who);
                break;
            case "strike":
                DuoModule.Start(who);
                break;
            case "show":
                Show(who, args.Length > 2);
                break;
            default:
                monitor.Log(Usage, LogLevel.Info);
                return;
        }
        monitor.Log("Done.", LogLevel.Info);
    }

    /// <summary>Only what is seen, over the monsters that are there or over nobody.</summary>
    private static void Show(NPC who, bool shining)
    {
        var enemies = new List<Monster>();
        foreach (NPC npc in Game1.currentLocation.characters)
        {
            if (npc is Monster monster && Vector2.Distance(npc.Tile, Game1.player.Tile) < 11f)
                enemies.Add(monster);
        }
        (Vector2 center, Vector2[] spots) = DuoModule.Aim(Game1.player, who, enemies);
        DuoShow.Begin(who, Game1.player, DuoArts.Of(who), center, spots, 1234, shining, mine: false, DuoModule.WeaponOf(Game1.player));
    }
}
