using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyBuddies.Bridge;

namespace ValleyBuddies.Utilities;

/// <summary>
/// v12.1.3 What is touched with a finger. On a phone the player zooms with two fingers, and everything a mod draws over the game
/// grows and shrinks with the map: with the view far away, the companions of the corner were too small for a finger. There, our
/// signs are drawn for a screen that always has the same height, so they take the same part of the glass at any zoom.
/// On a computer the size is always 1, and everything stays as it was.
/// </summary>
internal static class PhoneScreen
{
    /// <summary>The screen our signs are drawn for on a phone. The real one is a bit wider or a bit taller, never smaller.</summary>
    private const float Wide = 1024f, Tall = 576f;

    /// <summary>The smallest place a finger finds without trying twice, in our pixels. On a phone it is about seven millimetres.</summary>
    internal const int Finger = 60;

    /// <summary>A phone keeps the last touch as if it was a mouse that stays there. After this long, nothing is under it any more.</summary>
    internal const double RestMs = 2600;

    private const int Gap = 8;

    // not readonly, so that a phone can be tried on a computer
    private static bool _isPhone = Constants.TargetPlatform == GamePlatform.Android;
    private static readonly List<Rectangle> Taken = new();

    internal static bool IsPhone => _isPhone;

    // ------------------------------------------------------------------ the finger
    /// <summary>
    /// v13.1.1 Whether the last button was a finger on the glass. A phone has no button to talk or to open: SMAPI calls every touch a
    /// left click, which is the button of the tools, so whatever waited for the other button never heard the finger.
    /// </summary>
    internal static bool IsTouch { get; private set; }

    /// <summary>Hears the buttons before everybody else does.</summary>
    internal static void Listen(IModHelper helper) => helper.Events.Input.ButtonPressed += OnPressed;

    [EventPriority(EventPriority.High)]
    private static void OnPressed(object? sender, ButtonPressedEventArgs e) => IsTouch = IsTap(e.Button);

    internal static bool IsTap(SButton button) => _isPhone && button == SButton.MouseLeft;

    /// <summary>The button to talk, to open and to pick up. On a phone, a finger too.</summary>
    internal static bool IsAction(SButton button) => IsTap(button) || button.IsActionButton();

    /// <summary>The tile that a button is for. A finger means the one it touches; when that one is far, the game would answer with the tile in front of the farmer.</summary>
    internal static Vector2 TileOf(ButtonPressedEventArgs e) => IsTap(e.Button) ? e.Cursor.Tile : e.Cursor.GrabTile;

    /// <summary>Whether the finger touches the farmer. That is how something in the hand is used, as food is: a tap anywhere else is to walk.</summary>
    internal static bool IsOnFarmer(ButtonPressedEventArgs e)
    {
        Vector2 away = e.Cursor.AbsolutePixels - Game1.player.Position - new Vector2(32f, 32f);
        return MathF.Abs(away.X) <= 52f && away.Y is > -140f and < 44f;
    }

    // ------------------------------------------------------------------ the size
    /// <summary>How many pixels of the interface one of ours takes now. Always 1 on a computer.</summary>
    internal static float Size
    {
        get
        {
            if (!_isPhone)
                return 1f;
            float wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
            return wide < 1f || tall < 1f ? 1f : Math.Clamp(Math.Min(wide / Wide, tall / Tall), 0.2f, 10f);
        }
    }

    /// <summary>The same for the companions of the corner, with the size the player likes.</summary>
    internal static float CornerSize => _isPhone ? Size * Math.Clamp(ModEntry.Config?.PhoneCornerSize ?? 100, 60, 180) / 100f : 1f;

    /// <summary>The same for a window with fixed measures, which gets smaller when it would not fit in the glass.</summary>
    internal static float SizeFor(int wide, int tall) =>
        _isPhone ? Math.Max(0.1f, Math.Min(Size, Math.Min((Game1.uiViewport.Width - 24f) / wide, (Game1.uiViewport.Height - 24f) / tall))) : 1f;

    /// <summary>The whole screen, in our pixels.</summary>
    internal static (int X, int Y) View(float size) => ((int)(Game1.uiViewport.Width / size), (int)(Game1.uiViewport.Height / size));

    /// <summary>From pixels of the interface to ours.</summary>
    internal static int In(int pixels, float size) => size == 1f ? pixels : (int)MathF.Round(pixels / size);

    internal static Rectangle In(Rectangle area, float size) =>
        size == 1f ? area : new Rectangle(In(area.X, size), In(area.Y, size), (int)MathF.Ceiling(area.Width / size), (int)MathF.Ceiling(area.Height / size));

    /// <summary>From our pixels to those of the interface.</summary>
    internal static Rectangle Out(Rectangle area, float size) =>
        size == 1f ? area : new Rectangle((int)(area.X * size), (int)(area.Y * size), (int)MathF.Ceiling(area.Width * size), (int)MathF.Ceiling(area.Height * size));

    /// <summary>What is drawn from here to <see cref="Close"/> is drawn at this size. With a size of 1 nothing is touched.</summary>
    internal static void Open(SpriteBatch b, float size)
    {
        if (size == 1f)
            return;
        b.End();
        // letters that shrink lose whole strokes if the pixels between them are not mixed
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, size < 1f ? SamplerState.LinearClamp : SamplerState.PointClamp, null, null, null, Matrix.CreateScale(size, size, 1f));
    }

    internal static void Close(SpriteBatch b, float size)
    {
        if (size == 1f)
            return;
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
    }

    // ------------------------------------------------------------------ the corner
    /// <summary>Where the tools of the phone stand, in our pixels: a row at the top or at the bottom, or a column at the left.</summary>
    internal static Rectangle Tools(float size)
    {
        Rectangle tools = DevicePieces.PhoneTools();
        return tools.IsEmpty ? tools : In(tools, size);
    }

    /// <summary>
    /// The place for a sign of the left corner on a phone, in our pixels: out of the camera and the round corner of the glass, under
    /// the signs of the game, and without covering the tools nor the buttons that AliveNPCs has there.
    /// </summary>
    internal static (int X, int Y) Corner(int wide, int tall, int edge, int top, bool bottom, float size)
    {
        (int X, int Y) view = View(size);
        int left = Math.Max(edge, In(DevicePieces.SideEdge, size) + 2), y;
        if (bottom)
            y = Math.Max(edge, view.Y - tall - edge);
        else
        {
            // the signs of the game keep their size or grow with the zoom: whichever is lower
            y = Math.Max(top, In(HudCorner.BelowGameSigns(top), size));
            y = In(HudCorner.FirstFreeRow(HudCorner.CompanionCard, (int)(y * size), (int)(left * size), (int)(wide * size)), size);
        }

        Taken.Clear();
        Rectangle tools = Tools(size);
        if (!tools.IsEmpty)
            Taken.Add(tools);
        foreach (Rectangle button in AliveNpcsButtons.Shown())
            Taken.Add(In(button, size));

        // the nearest corner that they leave free, to their right or under them
        (int X, int Y) best = (left, y);
        float least = float.MaxValue;
        for (int column = -1; column < Taken.Count; column++)
        {
            int x = column < 0 ? left : Math.Max(left, Taken[column].Right + Gap);
            for (int row = -1; row < Taken.Count; row++)
            {
                int at = row < 0 ? y : Math.Max(y, Taken[row].Bottom + Gap);
                float far = (x - left) + (at - y) * 1.2f;
                if (far >= least || x + wide > view.X || at + tall > view.Y || !IsFree(new Rectangle(x, at, wide, tall)))
                    continue;
                least = far;
                best = (x, at);
            }
        }
        return best;
    }

    private static bool IsFree(Rectangle place)
    {
        foreach (Rectangle taken in Taken)
        {
            if (taken.Intersects(place))
                return false;
        }
        return true;
    }

    /// <summary>The given row for a sign of these columns, or the one under the tools when they are a row at the top.</summary>
    internal static int BelowTools(int y, int left, int wide, float size)
    {
        Rectangle tools = Tools(size);
        bool above = tools.Width > tools.Height && tools.Center.Y < View(size).Y / 2;
        return above && left < tools.Right && left + wide > tools.X && y < tools.Bottom + Gap ? tools.Bottom + Gap : y;
    }
}
