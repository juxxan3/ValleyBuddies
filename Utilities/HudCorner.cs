namespace ValleyBuddies.Utilities;

using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

/// <summary>
/// v10.0.1 The signs that share the top left corner of the screen. Each mod notes where its own stands this frame, and the
/// ones that come after open below it instead of covering it, whatever its height and whoever draws first.
/// The notes are plain numbers kept by the process (screen, turn -> x, y, width, height, time), so no mod needs another one
/// installed, nor a given version of it: when nobody else writes, the corner is simply free.
/// </summary>
internal static class HudCorner
{
    /// <summary>The turn of the companions' card. Turn 0 belongs to a compass, when some other mod shows one; the rest open below.</summary>
    public const int CompanionCard = 1;

    private const string SharedKey = "HudCorner.TopLeft";
    private const int Screens = 8;
    private const int Turns = 8;
    private const int Numbers = 5;

    private const int ToolbarWidth = 800;
    private const int GameSignBottom = 100;
    private const int Gap = 8;
    private const double FreshMs = 400.0;

    private static double[]? _notes;

    /// <summary>Notes where a sign stands this frame. An empty area means "I am here, but I draw nothing now".</summary>
    public static void Report(int turn, Rectangle area)
    {
        double[] table = GetNotes();
        int at = GetSlot(turn);
        table[at] = area.X;
        table[at + 1] = area.Y;
        table[at + 2] = area.Width;
        table[at + 3] = area.Height;
        table[at + 4] = GetNow();
    }

    /// <summary>v11.0.0 The corner that holds every sign drawn just now, in UI pixels from the top left. Empty when there is none.</summary>
    public static Point GetTakenCorner()
    {
        double[] table = GetNotes();
        double now = GetNow();
        double right = 0.0, bottom = 0.0;
        for (int turn = 0; turn < Turns; turn++)
        {
            int at = GetSlot(turn);
            if (table[at + 3] <= 0.0 || Math.Abs(now - table[at + 4]) >= FreshMs)
                continue;
            right = Math.Max(right, table[at] + table[at + 2]);
            bottom = Math.Max(bottom, table[at + 1] + table[at + 3]);
        }

        return new Point((int)right, (int)bottom);
    }

    /// <summary>The given row, or the first free one under the signs of the previous turns that stand over those columns.</summary>
    public static int FirstFreeRow(int turn, int y, int left, int width)
    {
        double[] table = GetNotes();
        double now = GetNow();
        for (int before = 0; before < turn; before++)
        {
            int at = GetSlot(before);
            if (table[at + 3] > 0.0
                && Math.Abs(now - table[at + 4]) < FreshMs
                && table[at] < left + width
                && table[at] + table[at + 2] > left)
            {
                y = Math.Max(y, (int)(table[at + 1] + table[at + 3]) + Gap);
            }
        }

        return y;
    }

    /// <summary>
    /// The given row, or the first free one under the game's toolbar when it stands at the top of the screen and overlaps
    /// those columns: the game moves it there whenever the player stands low, which is nearly always inside a house.
    /// </summary>
    public static int BelowToolbar(int y, int left, int width)
    {
        for (int i = 0; i < Game1.onScreenMenus.Count; i++)
        {
            if (Game1.onScreenMenus[i] is not Toolbar toolbar || toolbar.yPositionOnScreen >= Game1.uiViewport.Height / 2)
                continue;

            int toolbarLeft = (Game1.uiViewport.Width - ToolbarWidth) / 2;
            int toolbarBottom = toolbar.yPositionOnScreen - Gap;
            bool overlaps = left < toolbarLeft + ToolbarWidth && left + width > toolbarLeft && y < toolbarBottom;
            return overlaps ? toolbarBottom + Gap : y;
        }

        return y;
    }

    /// <summary>
    /// v11.0.0 The given row, or the first free one under a sign the game itself draws in that corner: the squids of the
    /// contest, the eggs of the desert, the coins of the casino, or the walnuts and gems that show for a moment.
    /// </summary>
    public static int BelowGameSigns(int y)
    {
        bool taken = Game1.specialCurrencyDisplay?.displayedCurrencies.Count > 0 || Game1.currentLocation switch
        {
            StardewValley.Locations.Club or StardewValley.Locations.DesertFestival => true,
            StardewValley.Locations.Beach => Game1.IsWinter && Game1.dayOfMonth is 12 or 13,
            _ => false
        };
        return taken ? Math.Max(y, GameSignBottom) : y;
    }

    private static int GetSlot(int turn) => (((Context.ScreenId % Screens) * Turns) + turn) * Numbers;

    private static double GetNow() => Math.Max(1.0, Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 1.0);

    private static double[] GetNotes()
    {
        if (_notes == null)
        {
            _notes = AppDomain.CurrentDomain.GetData(SharedKey) as double[];
            if (_notes == null || _notes.Length < Screens * Turns * Numbers)
            {
                _notes = new double[Screens * Turns * Numbers];
                AppDomain.CurrentDomain.SetData(SharedKey, _notes);
            }
        }

        return _notes;
    }
}
