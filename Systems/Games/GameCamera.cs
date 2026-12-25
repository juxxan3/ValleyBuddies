using System;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The camera while two friends play: it stays over the field or goes after a stone, and it gives itself back to the game
/// where the farmer is, without a jump.
/// </summary>
internal sealed class GameCamera
{
    private const double BackMs = 420;

    private Vector2 _center, _goal, _from;
    private float _spring = 0.006f;
    private double _back = -1;

    internal bool IsOn { get; private set; }

    private static Vector2 Now => new(Game1.viewport.X + Game1.viewport.Width / 2f, Game1.viewport.Y + Game1.viewport.Height / 2f);

    /// <summary>The camera goes there: at once behind the curtain, or little by little.</summary>
    internal void Look(Vector2 center, bool atOnce, float spring = 0.006f)
    {
        if (!IsOn)
        {
            IsOn = true;
            _center = Now;
        }
        _back = -1;
        _spring = spring;
        _goal = Inside(center);
        if (atOnce)
        {
            _center = _goal;
            Place();
        }
    }

    /// <summary>Goes back to the farmer, and then the game takes it again.</summary>
    internal void GoBack()
    {
        if (!IsOn || _back >= 0)
            return;
        _back = 0;
        _from = _center;
    }

    /// <summary>The game takes it now, wherever it is.</summary>
    internal void Drop()
    {
        if (!IsOn)
            return;
        IsOn = false;
        _back = -1;
        Game1.viewportFreeze = false;
    }

    internal void Tick(double ms)
    {
        if (!IsOn)
            return;
        if (_back >= 0)
        {
            _back += ms;
            float t = (float)Math.Min(1, _back / BackMs);
            t = t * t * (3f - 2f * t);
            Point feet = Game1.player.StandingPixel;
            _center = Vector2.Lerp(_from, Inside(new Vector2(feet.X, feet.Y)), t);
            Place();
            if (t >= 1f)
                Drop();
            return;
        }
        _center += (_goal - _center) * (1f - MathF.Exp(-_spring * (float)ms));
        Place();
    }

    private void Place()
    {
        Game1.viewportFreeze = true;
        Game1.viewport.X = (int)MathF.Round(_center.X - Game1.viewport.Width / 2f);
        Game1.viewport.Y = (int)MathF.Round(_center.Y - Game1.viewport.Height / 2f);
    }

    /// <summary>The nearest point from which nothing outside of the map is seen; a small map stays in the middle of the screen.</summary>
    private static Vector2 Inside(Vector2 center)
    {
        if (Game1.currentLocation?.Map is not { } map)
            return center;
        float wide = Game1.viewport.Width / 2f, tall = Game1.viewport.Height / 2f;
        return new Vector2(map.DisplayWidth <= wide * 2f ? map.DisplayWidth / 2f : Math.Clamp(center.X, wide, map.DisplayWidth - wide),
            map.DisplayHeight <= tall * 2f ? map.DisplayHeight / 2f : Math.Clamp(center.Y, tall, map.DisplayHeight - tall));
    }
}
