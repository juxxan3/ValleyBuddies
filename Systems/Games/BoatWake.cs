using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Games;

/// <summary>The foam a boat leaves behind: two lines that open little by little until the water forgets them.</summary>
internal sealed class BoatWake
{
    private const int Many = 72;
    private const double Lasts = 1900, EveryMs = 85;

    private readonly Vector2[] _at = new Vector2[Many], _drift = new Vector2[Many];
    private readonly double[] _born = new double[Many];
    private int _next;
    private double _wait;

    internal BoatWake() => Array.Fill(_born, -99999);

    /// <summary>With this speed and this side, the boat leaves this much.</summary>
    internal void Tick(Vector2 boat, int side, Vector2 speed, double ms, double now)
    {
        float pace = speed.Length();
        if (pace < 46f)
            return;
        _wait -= ms * Math.Min(1.6, pace / 150f);
        if (_wait > 0)
            return;
        _wait = EveryMs;
        Vector2 way = speed / pace, aside = new(-way.Y, way.X), stern = boat + BoatInk.Stern(side);
        for (int hand = -1; hand <= 1; hand += 2)
        {
            _at[_next] = stern + aside * (hand * (side is 0 or 2 ? 34f : 12f));
            _drift[_next] = aside * (hand * 15f) - way * 6f;
            _born[_next] = now;
            _next = (_next + 1) % Many;
        }
    }

    internal void Draw(SpriteBatch b, double now, BoatWater.Chart chart)
    {
        for (int i = 0; i < Many; i++)
        {
            float t = (float)((now - _born[i]) / Lasts);
            if (t is < 0f or >= 1f)
                continue;
            Vector2 at = _at[i] + _drift[i] * (t * (float)Lasts / 1000f);
            if (!chart.IsSea(at))
                continue;
            // it breaks into smaller pieces, in steps, as the foam of the game does
            int wide = t < 0.3f ? 20 : t < 0.6f ? 12 : t < 0.85f ? 8 : 4;
            Color tone = new Color(214, 240, 255) * (t < 0.3f ? 0.62f : t < 0.6f ? 0.46f : 0.3f);
            int x = (int)(at.X - Game1.viewport.X) / 4 * 4, y = (int)(at.Y - Game1.viewport.Y) / 4 * 4;
            b.Draw(Game1.staminaRect, new Rectangle(x - wide / 2, y, wide, 4), null, tone, 0f, Vector2.Zero, SpriteEffects.None, 0.0000026f);
        }
    }
}
