using System;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>What a key is called in the signs of the mod: the one that the player chose, for what they play with now.</summary>
internal static class KeyLabel
{
    /// <summary>
    /// The options menu writes a new key after the ones that were there, and those go on working. So the one to teach is the
    /// last of the list, never the first; a keyboard is taught keys of a keyboard and a gamepad buttons of a gamepad.
    /// </summary>
    internal static string Of(KeybindList keys)
    {
        string mine = string.Empty, other = string.Empty;
        foreach (Keybind bind in keys.Keybinds)
        {
            if (!bind.IsBound || bind.Buttons.Length == 0)
                continue;
            string name = string.Join("+", Array.ConvertAll(bind.Buttons, NameOf));
            if (bind.Buttons[0].TryGetController(out _) == Game1.options.gamepadControls)
                mine = name;
            else
                other = name;
        }
        return mine.Length > 0 ? mine : other.Length > 0 ? other : "?";
    }

    /// <summary>The one that the game itself uses to talk and to open, as it is set in its own options.</summary>
    internal static string ForAction()
    {
        if (Game1.options.gamepadControls)
            return "A";
        foreach (InputButton button in Game1.options.actionButton)
        {
            if (!button.mouseLeft && !button.mouseRight)
                return NameOf(button.ToSButton());
        }
        return NameOf(SButton.MouseRight);
    }

    /// <summary>As it is written on the key itself, when that is shorter or clearer than its name.</summary>
    private static string NameOf(SButton button)
    {
        if (button is >= SButton.D0 and <= SButton.D9)
            return ((int)button - (int)SButton.D0).ToString();
        if (button is >= SButton.NumPad0 and <= SButton.NumPad9)
            return "Num " + ((int)button - (int)SButton.NumPad0);
        string name = button switch
        {
            SButton.LeftStick => "L3",
            SButton.RightStick => "R3",
            SButton.LeftShoulder => "LB",
            SButton.RightShoulder => "RB",
            SButton.LeftTrigger => "LT",
            SButton.RightTrigger => "RT",
            SButton.LeftShift or SButton.RightShift => "Shift",
            SButton.LeftControl or SButton.RightControl => "Ctrl",
            SButton.LeftAlt or SButton.RightAlt => "Alt",
            SButton.MouseLeft => "Mouse 1",
            SButton.MouseRight => "Mouse 2",
            SButton.MouseMiddle => "Mouse 3",
            SButton.MouseX1 => "Mouse 4",
            SButton.MouseX2 => "Mouse 5",
            SButton.OemComma => ",",
            SButton.OemPeriod => ".",
            SButton.OemMinus => "-",
            SButton.OemPlus => "+",
            _ => button.ToString()
        };
        if (name.StartsWith("Oem", StringComparison.Ordinal))
            return name[3..];
        return name.StartsWith("Controller", StringComparison.Ordinal) ? name["Controller".Length..] : name;
    }
}
