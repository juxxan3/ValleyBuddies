using System;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>A console command to dress somebody without the fitting room.</summary>
internal static class WardrobeCommands
{
    private const string Usage = "Usage: vb_wear <name> <item id, like (S)1001 (P)3 (H)5 (B)504> [more ids] | <name> off | <name> what";

    internal static void Register(IModHelper helper, IMonitor monitor) =>
        helper.ConsoleCommands.Add("vb_wear", "The clothes of the companions (testing). " + Usage, (_, args) => Run(args, monitor));

    private static void Run(string[] args, IMonitor monitor)
    {
        if (!Context.IsWorldReady || args.Length < 2 || Game1.getCharacterFromName(args[0]) is not { } who || !WardrobeModule.CanWear(who, out bool onlyHats))
        {
            monitor.Log(Usage + " (somebody who can change clothes)", LogLevel.Info);
            return;
        }

        if (args[1] is "off" or "what")
        {
            foreach (WearSlot slot in Enum.GetValues<WearSlot>())
            {
                Item? item = args[1] == "off" ? WardrobeModule.TakeOff(who.Name, slot) : WardrobeModule.Wearing(who.Name, slot);
                if (item != null)
                    monitor.Log($"{slot}: {item.QualifiedItemId}", LogLevel.Info);
                if (item != null && args[1] == "off")
                    GiveBack(who.Name, item);
            }

            return;
        }

        for (int i = 1; i < args.Length; i++)
        {
            Item? item = ItemRegistry.Create(args[i], allowNull: true);
            if (item == null || Garments.SlotOf(item) is not { } slot || onlyHats && slot != WearSlot.Hat)
            {
                monitor.Log($"{args[i]} cannot be worn by {who.Name}.", LogLevel.Info);
                continue;
            }

            if (WardrobeModule.PutOn(who.Name, item) is { } before)
                GiveBack(who.Name, before);
        }

        monitor.Log("Done.", LogLevel.Info);
    }

    /// <summary>What they take off goes back to whoever it belongs to.</summary>
    private static void GiveBack(string who, Item item)
    {
        if (Closets.IsTheirs(item))
            Closets.Keep(who, item);
        else
            Game1.player.addItemByMenuIfNecessary(item);
    }
}
