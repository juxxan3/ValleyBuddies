using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// Driving with a finger, for whoever plays on a phone, where there is no keyboard: the kart goes to where the finger is, and
/// what the other keys do is in three buttons at the corners. On a computer nothing of this is ever seen.
/// </summary>
internal static class TouchReins
{
    private enum Pad { None, View, Act, Leave }

    /// <summary>Where the kart is seen, when it is seen from above.</summary>
    internal static Vector2 Middle { private get; set; }

    private static bool _isRace, _isTop;

    internal static float Size => Math.Clamp(PhoneScreen.Size, 1f, 1.8f);

    internal static Vector2 Finger => new(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));

    internal static bool IsHeld => Game1.input.GetMouseState().LeftButton == ButtonState.Pressed;

    /// <summary>What the finger asks of the kart, as if it was a stick. Nothing when there is no finger, or when it is on a button.</summary>
    internal static Vector2? Stick(float flat)
    {
        if (!PhoneScreen.IsPhone || !IsHeld || Hit() != Pad.None)
            return null;
        Vector2 finger = Finger;
        float wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
        if (flat > 0.5f)
        {
            Vector2 way = finger - (Middle == Vector2.Zero ? new Vector2(wide / 2f, tall / 2f) : Middle);
            float far = way.Length();
            return far < 36f ? null : new Vector2(way.X, -way.Y) / far;
        }
        float side = (finger.X - wide / 2f) / (wide * 0.3f);
        if (MathF.Abs(side) < 0.12f)
            side = 0f;
        return new Vector2(Math.Clamp(side, -1f, 1f), finger.Y > tall * 0.84f ? -1f : 1f);
    }

    /// <summary>While somebody drives: the key that this finger stands for. None when it is the one that drives.</summary>
    internal static SButton Driving() => Hit() switch
    {
        Pad.Leave => SButton.Escape,
        Pad.View => SButton.V,
        Pad.Act => SButton.ControllerX,
        _ => SButton.None
    };

    /// <summary>While the road is chosen: the sides change it, the line of the level makes it easier or harder, and the rest begins.</summary>
    internal static SButton Picking()
    {
        Vector2 finger = Finger;
        float side = finger.X / Game1.uiViewport.Width, foot = Game1.uiViewport.Height - finger.Y;
        if (Hit() == Pad.Leave)
            return SButton.Escape;
        if (foot is > 184f and < 286f && side is > 0.25f and < 0.75f)
            return side < 0.5f ? SButton.Down : SButton.Up;
        return side < 0.25f ? SButton.Left : side > 0.75f ? SButton.Right : SButton.Enter;
    }

    /// <summary>While one waits, or when it is over: anywhere goes on.</summary>
    internal static SButton Waiting() => Hit() == Pad.Leave ? SButton.Escape : SButton.Enter;

    /// <param name="act">What the middle button does, or nothing when now it does nothing.</param>
    /// <param name="isRace">In a race the small map of the course is in that corner, and the buttons go over it.</param>
    internal static void Draw(SpriteBatch b, float seen, string? act, string leave, bool isRace)
    {
        (_isRace, _isTop) = (isRace, false);
        if (!PhoneScreen.IsPhone || seen < 0.03f)
            return;
        DrawPad(b, Pad.View, I18n.Get("touch.view"), seen);
        if (act != null)
            DrawPad(b, Pad.Act, act, seen);
        DrawPad(b, Pad.Leave, leave, seen);
    }

    internal static void DrawPicking(SpriteBatch b, float seen, bool hasRoads)
    {
        _isTop = true;
        if (!PhoneScreen.IsPhone || seen < 0.03f)
            return;
        float wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
        if (hasRoads)
        {
            RaceBoard.Say(b, "<", wide * 0.08f, tall * 0.44f, 2.4f, RaceBoard.Gold, seen);
            RaceBoard.Say(b, ">", wide * 0.92f, tall * 0.44f, 2.4f, RaceBoard.Gold, seen);
        }
        RaceBoard.Say(b, "-", wide * 0.31f, tall - 266f, 1.7f, RaceBoard.Milk, seen);
        RaceBoard.Say(b, "+", wide * 0.69f, tall - 266f, 1.7f, RaceBoard.Milk, seen);
        DrawPad(b, Pad.Leave, I18n.Get("touch.quit"), seen);
    }

    internal static void DrawLeave(SpriteBatch b, float seen)
    {
        _isTop = true;
        if (PhoneScreen.IsPhone && seen >= 0.03f)
            DrawPad(b, Pad.Leave, I18n.Get("touch.quit"), seen);
    }

    private static Rectangle BoxOf(Pad pad)
    {
        const int edge = 22;
        int wide = (int)(176 * Size), tall = (int)(88 * Size);
        if (pad == Pad.Leave)
            return new Rectangle(edge, _isTop ? edge : Game1.uiViewport.Height - tall - edge, wide, tall);
        // on the road the bar of the energy is in the corner, and in a race the map of the course
        int x = Game1.uiViewport.Width - wide - edge - (_isRace ? 0 : 74), foot = Game1.uiViewport.Height - edge - (_isRace ? 236 : 0);
        return new Rectangle(x, foot - tall - (pad == Pad.Act ? tall + 14 : 0), wide, tall);
    }

    private static Pad Hit()
    {
        Point at = Finger.ToPoint();
        return BoxOf(Pad.View).Contains(at) ? Pad.View : BoxOf(Pad.Act).Contains(at) ? Pad.Act : BoxOf(Pad.Leave).Contains(at) ? Pad.Leave : Pad.None;
    }

    private static void DrawPad(SpriteBatch b, Pad pad, string words, float seen) => DrawBox(b, BoxOf(pad), words, seen);

    /// <summary>A button for a finger: it goes down while it is touched, and its words are gold while what it does goes on.</summary>
    internal static void DrawBox(SpriteBatch b, Rectangle box, string words, float seen, bool isOn = false)
    {
        bool isDown = IsHeld && box.Contains(Finger.ToPoint());
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), box.X, box.Y + (isDown ? 4 : 0), box.Width, box.Height, Color.White * (seen * (isDown ? 1f : 0.88f)), 1f, false);
        RaceBoard.Say(b, words, box.Center.X, box.Center.Y - 21f * Size + (isDown ? 4 : 0), 0.8f * Size, isOn ? RaceBoard.Gold : RaceBoard.Milk, seen);
    }
}
