using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// v13.4.0 Flying with one finger. A phone has no keys: what is a key on a computer is a button on the screen here, and a finger anywhere
/// else is the stick of the plane. On a computer none of this is seen.
/// </summary>
internal static class SkyReins
{
    private enum Pad { None, Chart, Wind, View, Photo, Roll }

    private static readonly Pad[] All = { Pad.Chart, Pad.Wind, Pad.View, Pad.Photo, Pad.Roll };

    private static bool _rolls;

    /// <summary>The wind blows until its button is touched again.</summary>
    internal static bool IsWindy { get; private set; }

    /// <summary>Whether the button of the roll has just been touched. It is only told once.</summary>
    internal static bool TakeRoll()
    {
        bool rolls = _rolls;
        _rolls = false;
        return rolls;
    }

    /// <summary>The finger that steers, or none.</summary>
    internal static Vector2? Stick() => TouchReins.IsHeld && Hit() == Pad.None ? TouchReins.Finger : null;

    /// <summary>The key that a finger stands for. None when what it asked for is already done.</summary>
    internal static SButton Meant(RallyDesk? desk)
    {
        switch (Hit())
        {
            case Pad.Chart:
                IsWindy = false;
                return SButton.Escape;
            case Pad.View:
                return SButton.V;
            case Pad.Photo:
                return SButton.P;
            case Pad.Wind:
                IsWindy = !IsWindy;
                SeasonGame.Say("smallSelect", IsWindy ? 1500 : 1000, 0.7f);
                return SButton.None;
            case Pad.Roll:
                _rolls = true;
                return SButton.None;
            default:
                return desk != null && desk.IsAnswer(TouchReins.Finger.ToPoint()) ? SButton.R : SButton.MouseLeft;
        }
    }

    internal static void Draw(SpriteBatch b, float seen, bool isRally)
    {
        if (!PhoneScreen.IsPhone || seen < 0.03f)
            return;
        foreach (Pad pad in All)
            TouchReins.DrawBox(b, BoxOf(pad), I18n.Get(WordsOf(pad, isRally)), seen, pad == Pad.Wind && IsWindy);
    }

    private static string WordsOf(Pad pad, bool isRally) => pad switch
    {
        Pad.Chart => isRally ? "touch.quit" : "touch.chart",
        Pad.Wind => "touch.wind",
        Pad.View => "touch.view",
        Pad.Photo => "touch.photo",
        _ => "touch.roll"
    };

    private static Rectangle BoxOf(Pad pad)
    {
        // above the companion on one side, and between the map of the rings and the wind that is left on the other
        const int edge = 22, gap = 14, overMate = 190, overWind = 84;
        int wide = (int)(176 * TouchReins.Size), tall = (int)(88 * TouchReins.Size), row = pad switch { Pad.Wind or Pad.Photo => 1, Pad.Roll => 2, _ => 0 };
        bool isLeft = pad is Pad.Chart or Pad.Wind;
        return new Rectangle(isLeft ? edge : Game1.uiViewport.Width - wide - edge, Game1.uiViewport.Height - (isLeft ? overMate : overWind) - tall - row * (tall + gap), wide, tall);
    }

    private static Pad Hit()
    {
        Point finger = TouchReins.Finger.ToPoint();
        return Array.Find(All, pad => BoxOf(pad).Contains(finger));
    }
}
