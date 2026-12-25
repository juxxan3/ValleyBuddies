using System;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

/// <summary>
/// v9.5.0 A harmless joke: gold that lands in the wallet out of nowhere (a console command, typically) is remembered for a
/// few days, and the people around the farmer notice. It never takes money away and never blocks ordinary play.
/// A jump only counts when nothing in the game could have paid it: no menu, no dialogue, no event, no minigame, no day
/// change, and nobody else online (the wallet can be shared). No Harmony patch: the wallet is simply read once per tick.
/// </summary>
internal static class MoneyOriginService
{
    private const string DayKey = "ValleyBuddies/OddMoneyDay";
    private const int Threshold = 25000;
    private const int DaysRemembered = 7;
    private const int QuietTicksAfterBusy = 120;
    private const int TeaseDelayTicks = 150;

    private static int _lastMoney = -1;
    private static long _lastPlayerId;
    private static int _quietTicks = QuietTicksAfterBusy;
    private static int _teaseIn = -1;

    /// <summary>Called on a new day, on load and on the title screen: the next reading starts from scratch.</summary>
    public static void Reset()
    {
        _lastMoney = -1;
        _quietTicks = QuietTicksAfterBusy * 2;
        _teaseIn = -1;
    }

    public static void Update()
    {
        if (!Context.IsWorldReady || Game1.player == null)
        {
            _lastMoney = -1;
            return;
        }

        var player = Game1.player;
        int money = player.Money;
        bool busy = Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.eventUp || Game1.currentMinigame != null
            || Game1.newDay || Game1.fadeToBlack || Game1.IsMultiplayer;
        if (busy)
            _quietTicks = QuietTicksAfterBusy;
        else if (_quietTicks > 0)
            _quietTicks--;

        // A cheat menu pays while it is open: that is the one menu that does not excuse the jump
        bool cheatMenu = !Game1.IsMultiplayer && !Game1.eventUp
            && Game1.activeClickableMenu?.GetType().FullName?.Contains("Cheat", StringComparison.OrdinalIgnoreCase) == true;
        if (_lastMoney >= 0 && _lastPlayerId == player.UniqueMultiplayerID && (_quietTicks == 0 || cheatMenu) && money - _lastMoney >= Threshold)
        {
            player.modData[DayKey] = Game1.Date.TotalDays.ToString();
            _teaseIn = TeaseDelayTicks;
        }
        _lastMoney = money;
        _lastPlayerId = player.UniqueMultiplayerID;

        if (_teaseIn > 0 && --_teaseIn == 0)
            Tease();
    }

    /// <summary>True while the neighbours still remember the gold that fell from the sky.</summary>
    public static bool IsOdd(Farmer? who)
    {
        if (who == null || !who.modData.TryGetValue(DayKey, out string? raw) || !int.TryParse(raw, out int day))
            return false;
        int age = Game1.Date.TotalDays - day;
        return age >= 0 && age < DaysRemembered;
    }

    /// <summary>Whoever is walking with the farmer saw it happen and pretends not to.</summary>
    private static void Tease()
    {
        var loc = Game1.currentLocation;
        if (loc == null || Game1.eventUp)
            return;
        foreach (string name in NpcActionExecutor.Instance.GetActiveCompanionNames())
        {
            var npc = loc.getCharacterFromName(name);
            if (npc == null)
                continue;
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, I18n.Get($"companion.odd_money.v{1 + Game1.random.Next(3)}"), 4000);
            return;
        }
    }
}
