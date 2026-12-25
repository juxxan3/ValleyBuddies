using System;
using System.Linq;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>A console command to pin a note on the board of the workshop without waiting for it.</summary>
internal static class OrderCommands
{
    private const string Usage = "Usage: vb_order <key, like leah.cabin> | any <trade> <color> <name> | list | clear";

    internal static void Register(IModHelper helper, IMonitor monitor) =>
        helper.ConsoleCommands.Add("vb_order", "The orders of the neighbours (testing). " + Usage, (_, args) => Run(args, monitor));

    private static void Run(string[] args, IMonitor monitor)
    {
        if (!Context.IsWorldReady || args.Length == 0)
        {
            monitor.Log(Usage, LogLevel.Info);
            return;
        }

        switch (args[0].ToLowerInvariant())
        {
            case "clear":
                OrderBook.Wipe();
                OrderPost.Wipe();
                monitor.Log("The board is empty, as if the workshop had never been opened.", LogLevel.Info);
                return;
            case "list":
                foreach (Order note in OrderBook.Notes)
                    monitor.Log(note.Write(), LogLevel.Info);
                monitor.Log("Stories: " + string.Join(", ", OrderWishes.All.Select(static wish => wish.Key)), LogLevel.Info);
                return;
        }

        // the notes without a story of their own always ask for one color
        bool isPlain = args[0].Equals(Order.Plain, StringComparison.OrdinalIgnoreCase),
            isOneColor = args.Length > 3 && Enum.TryParse(args[2], ignoreCase: true, out OrderTone tone) && tone is not (OrderTone.Any or OrderTone.Many or OrderTone.Few);
        Order? order = isPlain ? isOneColor ? OrderBook.Pin(Order.Plain, args[3], args[1], args[2]) : null : OrderBook.Pin(args[0]);
        monitor.Log(order == null ? "Nobody asks for that. " + Usage : $"Pinned: {order.Write()}", LogLevel.Info);
    }
}
