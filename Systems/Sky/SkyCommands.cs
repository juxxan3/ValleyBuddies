using System;
using System.Linq;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Sky;

/// <summary>A console command to test the skies without waiting for the days to pass.</summary>
internal static class SkyCommands
{
    private const string Usage = "Usage: vb_sky open <name> | star <name> <kind> | wish <name> <kind> | fill <name> [stars] | frame <name> | erase <name> | kinds";

    internal static void Register(IModHelper helper, IMonitor monitor) =>
        helper.ConsoleCommands.Add("vb_sky", "The sky of the two (testing). " + Usage, (_, args) => Run(args, monitor));

    private static void Run(string[] args, IMonitor monitor)
    {
        if (!Context.IsWorldReady || args.Length == 0)
        {
            monitor.Log(Usage, LogLevel.Info);
            return;
        }
        if (args[0] == "kinds")
        {
            monitor.Log(string.Join(", ", SkyKinds.Every.Select(kind => kind.Key)), LogLevel.Info);
            return;
        }
        if (args.Length < 2)
        {
            monitor.Log(Usage, LogLevel.Info);
            return;
        }

        string name = args[1];
        NPC? who = Game1.getCharacterFromName(name, mustBeVillager: false);
        Farmer me = Game1.player;
        switch (args[0])
        {
            case "open":
                SkyMenu.Open(name);
                return;
            case "erase":
                SkyMemory.Erase(me, name);
                break;
            case "frame":
                SkyFrame.Give(me, name);
                break;
            case "star" when who != null && args.Length > 2:
                SkyMoments.LightNow(who, args[2]);
                break;
            case "wish" when who != null && args.Length > 2:
                SkyMoments.WishNow(who, args[2]);
                break;
            case "fill":
                int stars = args.Length > 2 && int.TryParse(args[2], out int asked) ? Math.Clamp(asked, 0, SkyFigure.Full) : SkyFigure.Full;
                SkyMemory.Erase(me, name);
                SkyPage page = SkyMemory.Of(me, name);
                string[] places = { "Beach", "Forest", "Mountain", "Town", "Saloon", "Farm", "Woods", "BusStop" };
                SkyMoment[] kinds = SkyKinds.Every.ToArray();
                for (int i = 0; i < stars; i++)
                {
                    SkyMoment kind = i == 0 ? kinds.First(k => k.Key == "walk") : kinds[(i * 5 + name.Length) % kinds.Length];
                    page.Stars.Add(new SkyStar(kind.Key, Math.Max(0, Game1.Date.TotalDays - (stars - i) * 2), 900 + i * 100, places[i % places.Length]));
                }
                SkyMemory.Keep(me, page);
                break;
            default:
                monitor.Log(Usage, LogLevel.Info);
                return;
        }
        monitor.Log("Done.", LogLevel.Info);
    }
}
