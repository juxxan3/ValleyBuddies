using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What a plane is flown with: keys, the mouse or a gamepad, whatever was touched last. The keys are the ones of the game.</summary>
internal sealed class Helm
{
    /// <summary>After a key, the mouse waits this long before it takes over.</summary>
    private const float Quiet = 1.1f;

    private float _turn, _rise, _still = 99f;
    private Vector2? _mouse;
    private bool _twirling;

    private float _held;

    /// <summary>It is being flown with the mouse.</summary>
    public bool ByMouse { get; private set; }

    /// <summary>Somebody has touched something that steers.</summary>
    public bool Touched { get; private set; }

    /// <param name="listens">Whether anybody is at the controls; if not, it only watches for somebody who wants them.</param>
    public Stick Read(float dt, bool listens)
    {
        KeyboardState keys = Game1.input.GetKeyboardState();
        GamePadState pad = Game1.input.GetGamePadState();
        MouseState click = Game1.input.GetMouseState();
        bool Down(InputButton[] buttons, Keys other) => Game1.isOneOfTheseKeysDown(keys, buttons) || keys.IsKeyDown(other);
        float x = (Down(Game1.options.moveRightButton, Keys.Right) || pad.IsButtonDown(Buttons.DPadRight) ? 1f : 0f) - (Down(Game1.options.moveLeftButton, Keys.Left) || pad.IsButtonDown(Buttons.DPadLeft) ? 1f : 0f);
        float y = (Down(Game1.options.moveUpButton, Keys.Up) || pad.IsButtonDown(Buttons.DPadUp) ? 1f : 0f) - (Down(Game1.options.moveDownButton, Keys.Down) || pad.IsButtonDown(Buttons.DPadDown) ? 1f : 0f);
        Vector2 stick = pad.ThumbSticks.Left;
        if (stick.LengthSquared() > 0.03f)
            (x, y) = (Curve(stick.X), Curve(stick.Y));
        Touched = x != 0f || y != 0f;
        _still = Touched ? 0f : _still + dt;

        Vector2 now = new(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)), middle = new(Game1.uiViewport.Width / 2f, Game1.uiViewport.Height * 0.54f);
        _mouse ??= now;
        if (PhoneScreen.IsPhone)
        {
            // the plane goes to the finger while it is on the screen, and flies straight when it is not
            Vector2? finger = SkyReins.Stick();
            _held = finger != null ? _held + dt : 0f;
            ByMouse = finger != null && listens;
            Touched |= _held > 0.25f;
            now = finger ?? middle;
        }
        else if (Touched || !listens)
            (ByMouse, _mouse) = (false, now);
        else if (!ByMouse && _still > Quiet && Vector2.Distance(now, _mouse.Value) > 40f && !Game1.options.gamepadControls)
            ByMouse = true;
        bool invert = TogetherOptions.Current.FlightInverted;
        if (ByMouse)
        {
            x = Curve(Math.Clamp((now.X - middle.X) / (Game1.uiViewport.Width * 0.32f), -1f, 1f));
            y = Curve(Math.Clamp((middle.Y - now.Y) / (Game1.uiViewport.Height * 0.34f), -1f, 1f));
        }
        else if (invert)
        {
            y = -y;
        }
        if (!listens)
            (x, y) = (0f, 0f);
        _turn = Toward(_turn, x, dt * (x == 0f ? 6f : 4.4f));
        _rise = Toward(_rise, y, dt * (y == 0f ? 6f : 3.8f));

        bool blow = keys.IsKeyDown(Keys.Space) || (PhoneScreen.IsPhone ? SkyReins.IsWindy : click.LeftButton == ButtonState.Pressed) || Game1.isOneOfTheseKeysDown(keys, Game1.options.useToolButton) || pad.IsButtonDown(Buttons.X) || pad.Triggers.Right > 0.3f;
        bool slow = keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl) || pad.Triggers.Left > 0.3f;
        bool twirl = PhoneScreen.IsPhone && SkyReins.TakeRoll() || keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift) || pad.IsButtonDown(Buttons.LeftShoulder) || pad.IsButtonDown(Buttons.RightShoulder);
        bool fresh = twirl && !_twirling;
        _twirling = twirl;
        return listens ? new Stick(_turn, _rise, blow, slow, fresh) : default;
    }

    private static float Curve(float v) => MathF.Sign(v) * MathF.Pow(MathF.Min(1f, MathF.Abs(v)), 1.4f);

    private static float Toward(float from, float to, float step) => from < to ? MathF.Min(to, from + step) : MathF.Max(to, from - step);
}
