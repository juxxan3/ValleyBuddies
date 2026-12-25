using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// How the ride is seen: what floats, what the water gives back upside down, the lights of the night and the glints of the day,
/// and the board, where the flowers take their color and everybody who has been met has a place.
/// </summary>
internal sealed partial class BoatGame
{
    /// <summary>From the lowest to the highest of what lies on the water. All of it goes under the people and over the water.</summary>
    private const float GlintDepth = 0.0000016f, MirrorDepth = 0.0000022f, LightDepth = 0.0000029f, LineDepth = 0.0000032f, StarDepth = 0.0000034f;

    private static readonly Color Sleeping = new(158, 160, 192);

    private readonly BoatWake _wake = new();
    private readonly Texture2D?[] _mirrors = new Texture2D?[4];

    /// <summary>The farmer, as the water sees them: which picture, looking where.</summary>
    private static readonly (int Picture, int Facing, bool Flip)[] Seen = { (26, 2, false), (35, 3, true), (12, 0, false), (35, 1, false) };

    internal override void Sketch(SpriteBatch b)
    {
        for (int side = 0; side < _mirrors.Length; side++)
        {
            if (_mirrors[side] != null)
                continue;
            (int picture, int facing, bool flip) = Seen[side];
            if (DuoFace.Small(b, Me, picture, facing, flip, ModEntry.ModMonitor) is not { } small)
                return;
            var copy = new Texture2D(Game1.graphics.GraphicsDevice, small.Wide, small.Tall);
            copy.SetData(small.Pixels);
            _mirrors[side] = copy;
            return;                                         // one in each frame is enough: the curtain is closed for a while
        }
    }

    private void ForgetMirrors()
    {
        foreach (Texture2D? picture in _mirrors)
            picture?.Dispose();
        Array.Clear(_mirrors);
    }

    private void Foam(double ms) => _wake.Tick(_at, _side, _speed, ms, _life);

    // ------------------------------------------------------------------ the lights of the night
    private LightSource? _lampLight, _moonLight;
    private readonly LightSource?[] _flowerLights = new LightSource?[Flowers];

    private void Shine()
    {
        if (!_isAboard)
            return;
        _isDark = Game1.isDarkOut(Place) || Game1.isStartingToGetDarkOut(Place);
        if (!_isDark)
            return;
        // the colors of a light are what it takes away from the dark
        float beat = 0.03f * MathF.Sin((float)_life * 0.009f) + 0.02f * MathF.Sin((float)_life * 0.023f);
        _lampLight ??= new LightSource(LampId, 4, _at, 2.6f, new Color(12, 52, 108));
        _lampLight.position.Value = _at + new Vector2(BoatInk.Flame(_side).X * 0.4f, -50f);
        _lampLight.radius.Value = 2.7f + beat + 0.8f * Chord;
        Game1.currentLightSources[LampId] = _lampLight;
        // where the moon is there is no night; on the ground there is no moon
        if (_chart.IsSea(MoonAt))
        {
            _moonLight ??= new LightSource(MoonId, 4, MoonAt, 1.5f, new Color(84, 66, 34));
            _moonLight.position.Value = MoonAt;
            Game1.currentLightSources[MoonId] = _moonLight;
        }
        else
        {
            Game1.currentLightSources.Remove(MoonId);
        }
        foreach (Flower flower in _flowers)
        {
            if (flower.Order < 0)
                continue;
            int i = flower.Order;
            Color tone = BoatInk.Tones[i];
            _flowerLights[i] ??= new LightSource(FlowerId + i, 4, flower.At, 0.9f, new Color(255 - tone.R, 255 - tone.G, 255 - tone.B) * 0.8f);
            LightSource light = _flowerLights[i]!;
            light.position.Value = flower.At - new Vector2(0f, 20f + flower.Lift);
            light.radius.Value = (float)Math.Min(1, (_life - flower.LitAt) / 500) * (0.95f + 0.7f * FlareOf(flower));
            Game1.currentLightSources[FlowerId + i] = light;
        }
    }

    private float FlareOf(Flower flower)
    {
        double since = _life - flower.FlareAt;
        return since < 0 ? 0f : since < 90 ? (float)since / 90f : MathF.Exp(-(float)(since - 90) / 620f);
    }

    // ------------------------------------------------------------------ on the map
    internal override void DrawWorld(SpriteBatch b, double now)
    {
        if (!_isAboard)
            return;
        DrawSurface(b);
        if (_isDark)
            DrawMoon(b);
        DrawGuide(b);
        DrawMirrors(b);
        _wake.Draw(b, _life, _chart);
        DrawLinesOnWater(b, LineDepth);
        for (int i = 0; i < _stars; i++)
            DrawStarOnWater(b, i, StarDepth, above: false);
        foreach (Flower flower in _flowers)
            DrawFlower(b, flower);
        DrawFolk(b);
        (int side, int oars, bool isLit) = Shape;
        BoatInk.Draw(b, Local(_at + new Vector2(0f, Bob)), _at.Y, side, oars, isLit, GameBoard.TheirTone(Who));
    }

    /// <summary>What a place of the water keeps for itself, always the same: a number from 0 to 1.</summary>
    private static float Hash(int x, int y, int salt)
    {
        uint n = (uint)(x * 374761393 + y * 668265263 + salt * 1274126177);
        n = (n ^ n >> 13) * 1274126177;
        return ((n ^ n >> 16) & 0xFFFF) / 65535f;
    }

    /// <summary>The sun, broken in small pieces, and what the season has let fall on the water. The boat pushes it aside.</summary>
    private void DrawSurface(SpriteBatch b)
    {
        const int cell = 112;
        int fromX = (int)MathF.Floor(Game1.viewport.X / (float)cell) - 1, fromY = (int)MathF.Floor(Game1.viewport.Y / (float)cell) - 1;
        int toX = (Game1.viewport.X + Game1.viewport.Width) / cell + 1, toY = (Game1.viewport.Y + Game1.viewport.Height) / cell + 1;
        Season season = Place.GetSeason();
        float time = (float)_life;
        for (int y = fromY; y <= toY; y++)
        {
            for (int x = fromX; x <= toX; x++)
            {
                float first = Hash(x, y, 1), second = Hash(x, y, 2);
                float beat = MathF.Sin(time * (0.0011f + 0.0006f * second) + first * 60f);
                if (beat > 0.84f)
                {
                    var world = new Vector2((x + first) * cell + time * 0.004f % cell, (y + second) * cell);
                    if (_chart.IsSea(world))
                        BoatInk.Piece(b, BoatInk.Glint, Local(world), (_isDark ? new Color(150, 180, 230) * 0.5f : Color.White * 0.8f) * ((beat - 0.84f) / 0.16f), 4f, 0f, GlintDepth);
                }

                float third = Hash(x, y, 3);
                if (season == Season.Summer || third > 0.2f)
                    continue;
                Vector2 there = new Vector2((x + second) * cell, (y + first) * cell) + new Vector2(MathF.Sin(time * 0.0005f + first * 40f) * 20f, MathF.Cos(time * 0.0004f + second * 40f) * 12f), off = there - _at;
                float near = off.Length();
                if (near is < 230f and > 1f)
                    there += off / near * ((230f - near) * 0.62f);
                if (!_chart.IsSea(there))
                    continue;
                float turn = MathF.Sin(time * 0.0006f + third * 90f) * 0.5f + first * 6f;
                if (season == Season.Winter)
                    CloudBits.Draw(b, third < 0.1f ? CloudBit.Flake : CloudBit.FlakeSmall, Local(there), Color.White * 0.55f, 4f, turn, GlintDepth);
                else
                    b.Draw(Game1.mouseCursors, Local(there), new Rectangle(352 + (int)(second * 3f) * 16, season == Season.Fall ? 1216 : 1184, 16, 16), Color.White * 0.9f, turn, new Vector2(8f), 3f, SpriteEffects.None, GlintDepth);
            }
        }
    }

    // ------------------------------------------------------------------ the way to the next one
    private readonly List<Vector2> _trail = new();
    private double _trailAt = -99999;

    private Flower? Nearest()
    {
        Flower? best = null;
        float least = float.MaxValue;
        foreach (Flower flower in _flowers)
        {
            float far = Vector2.DistanceSquared(flower.At, _at);
            if (flower.Order < 0 && far < least)
                (best, least) = (flower, far);
        }
        return best;
    }

    /// <summary>
    /// Now and then some glints leave the boat and run over the water to the flower that is nearest, around the islands. Who
    /// wants to look for them alone does not have to follow them.
    /// </summary>
    private void DrawGuide(SpriteBatch b)
    {
        const double period = 3400, runs = 1700;
        double at = _life % period;
        if (_mood != Mood.Rowing || Age <= 0 || _isLate || at > runs + 500)
            return;
        if (_life - _trailAt > period * 0.8)
        {
            _trailAt = _life;
            _trail.Clear();
            if (Nearest() is { } next)
            {
                int[] far = _chart.Far(BoatWater.TileOf(next.Home));
                Point here = _chart.Nearest(_at, _pool);
                _trail.Add(_at);
                for (int i = 0; i < 9 && _chart.At(far, here) > 0; i++)
                {
                    here = _chart.Ahead(far, here, 1);
                    _trail.Add(BoatWater.Middle(here));
                }
                if (_trail.Count < 3)
                    _trail.Add(next.Home);
            }
        }
        for (int i = 0; i < 6; i++)
        {
            float along = (float)(at - i * 90) / (float)runs;
            if (along is <= 0f or >= 1f || On(_trail, 120f + along * 420f) is not { } world || !_chart.IsSea(world))
                continue;
            float strength = MathF.Sin(along * MathF.PI) * (1f - i * 0.13f);
            BoatInk.Piece(b, BoatInk.Glint, Local(world) + new Vector2(0f, MathF.Sin(i * 1.9f) * 6f), new Color(255, 246, 190) * strength, 4f, 0f, LineDepth);
        }
    }

    /// <summary>The point of a line this far from its beginning.</summary>
    private static Vector2? On(List<Vector2> line, float far)
    {
        for (int i = 1; i < line.Count; i++)
        {
            float step = Vector2.Distance(line[i - 1], line[i]);
            if (step >= far && step > 0.01f)
                return Vector2.Lerp(line[i - 1], line[i], far / step);
            far -= step;
        }
        return null;
    }

    // ------------------------------------------------------------------ upside down
    /// <summary>One row of a picture on the water, only where there is water.</summary>
    private void Row(SpriteBatch b, Texture2D sheet, Rectangle row, Vector2 world, bool flip, Color tone)
    {
        float right = world.X + row.Width * 4f;
        if (_chart.IsSea(world) && _chart.IsSea(new Vector2(right - 1f, world.Y)) && _chart.IsSea(new Vector2((world.X + right) / 2f, world.Y)))
        {
            b.Draw(sheet, Local(world), row, tone, 0f, Vector2.Zero, 4f, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, MirrorDepth);
            return;
        }
        const int part = 8;
        for (int x = 0; x < row.Width; x += part)
        {
            var at = new Vector2(world.X + x * 4f, world.Y);
            if (!_chart.IsSea(at + new Vector2(part * 2f, 0f)))
                continue;
            int wide = Math.Min(part, row.Width - x);
            var piece = new Rectangle(flip ? row.Right - x - wide : row.X + x, row.Y, wide, 1);
            b.Draw(sheet, Local(at), piece, tone, 0f, Vector2.Zero, 4f, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, MirrorDepth);
        }
    }

    /// <summary>The farther from the boat, the more the water moves it, and the less is left of it.</summary>
    private float Wave(float down) => MathF.Round(MathF.Sin((float)_life * 0.0042f + down * 0.075f) * (2f + down * 0.045f) / 4f) * 4f;

    private void DrawMirrors(SpriteBatch b)
    {
        Color tint = _isDark ? new Color(96, 112, 158) : new Color(158, 196, 230);
        (float water, float rail) = BoatInk.Edge(_side);
        float edge = _at.Y + water - Bob * 0.5f;

        // of the two of them, what the wood does not hide: first who is farther from the water
        (Vector2 mine, _, Vector2 theirs, _) = BoatInk.Seats(_side);
        void Upside(Texture2D sheet, Rectangle piece, Vector2 feet, float top)
        {
            for (int row = piece.Height - 1; row >= 0; row--)
            {
                float y = top + row * 4f, down = water - y - 4f, strength = 0.5f * (1f - down / 250f);
                if (y < rail && down > 0f && strength > 0.02f)
                    Row(b, sheet, new Rectangle(piece.X, piece.Y + row, piece.Width, 1), new Vector2(_at.X + feet.X - piece.Width * 2f + Wave(down), edge + down), false, tint * strength);
            }
        }
        void Theirs()
        {
            if (Who.Sprite is { Texture: { } sheet } sprite)
                Upside(sheet, sprite.SourceRect, theirs, theirs.Y + 16f - _lift - sprite.SourceRect.Height * 4f);
        }
        if (_side != 0)
            Theirs();
        if (_mirrors[_side] is { IsDisposed: false } me)
            Upside(me, me.Bounds, mine, mine.Y + 16f - 128f - DuoFace.SmallAbove * 4f);
        if (_side == 0)
            Theirs();

        (Rectangle hull, Vector2 corner) = BoatInk.Under(_side);
        for (int row = 0; row < hull.Height; row++)
            Row(b, BoatInk.Sheet, new Rectangle(hull.X, hull.Y + row, hull.Width, 1), new Vector2(_at.X + corner.X + Wave(row * 3f), _at.Y + corner.Y + row * 4f), _side == 3, tint * 0.72f);

        // the lamp is a long trembling line
        if (_isDark || _mood != Mood.Rowing)
        {
            Vector2 flame = BoatInk.Flame(_side);
            float far = 2f * water - flame.Y;
            for (int i = 0; i < 9; i++)
            {
                float down = far - 40f + i * 14f;
                var at = new Vector2(_at.X + flame.X + Wave(down), _at.Y + down);
                if (_chart.IsSea(at))
                    BoatInk.Light(b, Local(at), 54f - MathF.Abs(i - 4f) * 7f, 18f, new Color(255, 196, 110), 0.5f * (1f - MathF.Abs(i - 4f) / 6f), MirrorDepth);
            }
        }
    }

    // ------------------------------------------------------------------ the flowers
    private void DrawFlower(SpriteBatch b, Flower flower)
    {
        bool lit = flower.Order >= 0;
        double since = _life - flower.LitAt;
        Color tone = lit ? BoatInk.Tones[flower.Order] : Sleeping;
        Vector2 at = Local(flower.At + new Vector2(0f, MathF.Round(MathF.Sin((float)_life * 0.0026f + flower.Home.X) * 2f)));
        if (flower.Lift > 0f)
        {
            // what is left of it on the water is its light
            BoatInk.Light(b, at, 130f, 78f, tone, 0.6f * Math.Max(0f, 1f - flower.Lift / 240f), LightDepth);
            BoatInk.Piece(b, new Rectangle(140, 182, 26, 20), at + new Vector2(0f, -12f), Color.White * Math.Max(0f, 1f - flower.Lift / 90f), 4f, 0f, StarDepth);
            return;
        }
        float echo = (float)(_life - flower.EchoAt), calls = echo is >= 0f and < 1100f ? MathF.Sin(echo / 1100f * MathF.PI) : 0f;
        float breath = 0.5f + 0.5f * MathF.Sin((float)_life * 0.0022f + flower.Home.Y);
        if (lit)
            BoatInk.Light(b, at + new Vector2(0f, 6f), 164f + 60f * FlareOf(flower), 96f + 34f * FlareOf(flower), tone, (_isDark ? 0.75f : 0.5f) + 0.25f * FlareOf(flower), LightDepth);
        else
            BoatInk.Light(b, at + new Vector2(0f, 6f), 128f + 90f * calls, 74f + 52f * calls, new Color(214, 222, 255), 0.2f + 0.2f * breath + 0.5f * calls, LightDepth);
        int open = lit ? Math.Clamp((int)(since / 170), 0, 2) : 0, flame = lit && since > 420 ? (int)(_life / 130 + flower.Order * 2) : -1;
        Color petals = lit ? Color.Lerp(Color.Lerp(tone, Color.White, 0.12f), Color.White, 0.6f * FlareOf(flower)) : Color.Lerp(Sleeping, Color.White, 0.18f * breath + 0.7f * calls);
        BoatInk.Flower(b, at + new Vector2(0f, 14f - MathF.Round(6f * FlareOf(flower))), open, petals, flame, DepthOf(flower.At.Y + 4f));
    }

    // ------------------------------------------------------------------ over the dark
    internal override void DrawAbove(SpriteBatch b, double now)
    {
        if (!_isAboard)
            return;
        if (_isDark && _chart.IsSea(MoonAt))
            BoatInk.Halo(b, Local(MoonAt), 250f, 190f, new Color(172, 192, 255), 0.2f);
        foreach (Flower flower in _flowers)
        {
            if (flower.Order < 0)
            {
                if (_isDark)
                    BoatInk.Halo(b, Local(flower.At), 96f, 74f, new Color(190, 204, 255), 0.2f + 0.08f * MathF.Sin((float)_life * 0.0022f + flower.Home.Y));
                continue;
            }
            Color tone = BoatInk.Tones[flower.Order];
            float flare = FlareOf(flower), up = flower.Lift, left = Math.Clamp(1.9f - up / 330f, 0f, 1f), shown = (float)Math.Min(1, (_life - flower.LitAt) / 400);
            Vector2 at = Local(flower.At) + new Vector2(up > 0f ? MathF.Sin((float)_life * 0.0011f + flower.Order * 1.9f) * Math.Min(34f, up * 0.2f) : 0f, -up);
            if (up > 0f)
                BoatInk.Flower(b, at + new Vector2(0f, 14f), 2, Color.Lerp(tone, Color.White, 0.2f) * left, (int)(_life / 130 + flower.Order), 1f, 4f, left, hasLeaf: false);
            BoatInk.Halo(b, at - new Vector2(0f, 14f), 132f + 120f * flare, 108f + 100f * flare, tone, shown * left * ((_isDark ? 0.42f : 0.16f) + 0.5f * flare));
        }
        for (int i = 0; i < _stars; i++)
            DrawStarOnWater(b, i, 1f, above: true);
        foreach (Wonder one in _wonders)
        {
            if (!one.IsHere)
                continue;
            if (one.Folk == Folk.Comet)
                DrawComet(b, one);
            else if (one.Folk == Folk.Jellies)
            {
                for (int i = 0; i < one.Each.Length; i++)
                    BoatInk.Halo(b, Local(one.Each[i]), 104f, 90f, i % 3 == 2 ? new Color(110, 255, 226) : new Color(226, 150, 255), (one.Step == 0 ? 0.2f : 0.42f) * (0.8f + 0.2f * MathF.Sin((float)_life * 0.0038f + i * 1.3f)));
            }
        }
        if (_isDark || _mood != Mood.Rowing)
            BoatInk.Halo(b, Local(_at + BoatInk.Flame(_side) + new Vector2(0f, Bob)), 108f, 96f, new Color(255, 190, 100), (_isDark ? 0.62f : 0.3f) + 0.06f * MathF.Sin((float)_life * 0.011f));
        DrawRinging(b);
    }

    /// <summary>The bell is heard, and also seen: two rings that open from the bow.</summary>
    private void DrawRinging(SpriteBatch b)
    {
        double since = _life - _bellAt;
        if (since > 760)
            return;
        Vector2 at = _at + BoatInk.Flame(_side) + new Vector2(0f, 28f);
        for (int i = 0; i < 2; i++)
        {
            float t = (float)(since - i * 170) / 560f;
            if (t is > 0f and < 1f)
                Ring(b, at, 20f + 92f * GameBoard.Ease(t), new Color(255, 236, 170) * (1f - t), 4, 1f, 20);
        }
    }

    /// <summary>The moon lies on the water at one side, and it does not move from there however much one rows.</summary>
    private Vector2 MoonAt => new(MathF.Round(Game1.viewport.X + Game1.viewport.Width * 0.78f), MathF.Round(Game1.viewport.Y + Game1.viewport.Height * 0.70f));

    /// <summary>The disc, row by row, as the ripples leave it, and under it the way of light that it makes on the water.</summary>
    private void DrawMoon(SpriteBatch b)
    {
        Rectangle moon = BoatInk.Moon;
        Vector2 middle = MoonAt;
        BoatInk.Light(b, Local(middle), 230f, 176f, new Color(150, 176, 255), 0.5f, GlintDepth);
        for (int row = 0; row < moon.Height; row++)
        {
            float low = Math.Max(0f, row - 16f), sway = MathF.Round(MathF.Sin((float)_life * 0.0016f + row * 0.62f) * (0.45f + low * 0.05f)) * 4f;
            bool gap = row > 14 && (row * 5 + (int)(_life / 520)) % 13 == 0;
            Row(b, BoatInk.Sheet, new Rectangle(moon.X, moon.Y + row, moon.Width, 1), middle + new Vector2(sway - moon.Width * 2f, (row - moon.Height / 2f) * 4f), false, Color.White * (gap ? 0.3f : 0.9f - low * 0.012f));
        }
        for (int i = 0; i < 9; i++)
        {
            float beat = MathF.Sin((float)_life * 0.0021f + i * 2.4f), wide = 11f - i * 0.9f + beat * 2f;
            var world = new Vector2(middle.X + MathF.Round(MathF.Sin((float)_life * 0.0011f + i * 1.7f) * (2f + i * 0.5f)) * 4f, middle.Y + 70f + i * 12f);
            if (wide > 1f && _chart.IsSea(world))
                b.Draw(Game1.staminaRect, new Rectangle((int)(Local(world).X - wide * 4f) / 4 * 4, (int)Local(world).Y / 4 * 4, (int)wide * 8, 4), null, new Color(255, 248, 226) * ((0.62f - i * 0.055f) * (0.72f + 0.28f * beat)), 0f, Vector2.Zero, SpriteEffects.None, MirrorDepth);
        }
    }

    /// <summary>A star falls, and what is seen from a boat is how it crosses the water.</summary>
    private void DrawComet(SpriteBatch b, Wonder one)
    {
        float t = Part(one, 1250);
        for (int i = 0; i < 26; i++)
        {
            float along = t * 1.35f - i * 0.013f;
            if (along is <= 0f or >= 1f)
                continue;
            Vector2 world = Vector2.Lerp(one.Home, one.Way, along);
            world.X += MathF.Round(MathF.Sin(world.Y * 0.08f + (float)_life * 0.006f) * 1.4f) * 4f;
            if (!_chart.IsSea(world) || IsOnBoat(world))
                continue;
            float left = 1f - i / 26f;
            Vector2 at = Local(world);
            int side = i < 3 ? 12 : i < 10 ? 8 : 4;
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X / 4 * 4 - side / 2, (int)at.Y / 4 * 4 - 2, side, 4), Color.Lerp(new Color(150, 200, 255), Color.White, left) * left);
            if (i == 0)
                BoatInk.Halo(b, at, 190f, 130f, new Color(190, 222, 255), 0.85f);
        }
    }

    // ------------------------------------------------------------------ the signs
    /// <summary>When the nearest flower is not on the screen, its bud is at the edge, with an arrow.</summary>
    internal override void DrawSigns(SpriteBatch b, double now)
    {
        if (_mood != Mood.Rowing || Age < 1500 || _isLate || Nearest() is not { } next)
            return;
        Vector2 ToSign(Vector2 world) => Utility.ModifyCoordinatesForUIScale(Local(world));
        Vector2 there = ToSign(next.At), here = ToSign(_at - new Vector2(0f, 40f));
        const float side = 70f, top = 176f, bottom = 84f;
        float wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
        if (there.X > 24f && there.X < wide - 24f && there.Y > 110f && there.Y < tall - 24f)
            return;
        Vector2 way = there - here;
        float share = 1f;
        if (way.X != 0f)
            share = Math.Min(share, way.X > 0f ? (wide - side - here.X) / way.X : (side - here.X) / way.X);
        if (way.Y != 0f)
            share = Math.Min(share, way.Y > 0f ? (tall - bottom - here.Y) / way.Y : (top - here.Y) / way.Y);
        Vector2 at = here + way * Math.Clamp(share, 0f, 1f), to = Vector2.Normalize(way);
        float push = 4f * MathF.Sin((float)now * 0.006f), open = (float)Math.Min(1, (Age - 1500) / 300);
        DuoInk.Soft(b, at, 96f, 84f, new Color(206, 220, 255), 0.4f * open);
        BoatInk.Piece(b, BoatInk.IconBud, at - to * 14f, Color.White * open, 4f);
        BoatInk.Piece(b, BoatInk.Arrow, at + to * (24f + push), Color.White * open, 3f, MathF.Atan2(to.Y, to.X));
    }

    // ------------------------------------------------------------------ the board
    internal override Point BoardSize => _mood == Mood.Rowing ? new Point(318, 158) : Point.Zero;

    /// <summary>
    /// Seven flowers in a row that take their color one after the other, between the two of them. Under them, in a smaller
    /// cloud, a place for everybody who can be met today.
    /// </summary>
    internal override bool DrawBoard(SpriteBatch b, SkyKind sky, CloudMood clouds, float open, double sinceMine, double now)
    {
        // nothing in front of the song
        if (_mood != Mood.Rowing)
            open *= 1f - (float)Math.Clamp((_life - _calledAt) / 420, 0, 1);
        if (open <= 0f)
            return true;
        var middle = new Vector2(Game1.uiViewport.Width / 2f, 60f - (1f - GameBoard.Spring(open)) * 200f);
        if (_wonders.Count > 0)
        {
            Vector2 small = middle + new Vector2(0f, 70f);
            GameBoard.Body(b, small, new Point(_wonders.Count * 14 + 5, 13), clouds, (int)(now / 260));
            for (int i = 0; i < _wonders.Count; i++)
            {
                Wonder one = _wonders[i];
                (Texture2D sheet, Rectangle piece) = StickerOf(one);
                var half = new Vector2(piece.Width / 2, piece.Height / 2);
                Vector2 at = GameBoard.Snap(small + new Vector2((i - (_wonders.Count - 1) / 2f) * 54f, 3f));
                float since = (float)(_life - one.MetAt), scale = one.Folk == Folk.Comet ? 3f : 2f;
                if (!one.IsMet)
                {
                    b.Draw(sheet, at, piece, new Color(44, 50, 92) * 0.34f, 0f, half, scale, SpriteEffects.None, 1f);
                    continue;
                }
                if (since < 900f)
                    DuoInk.Soft(b, at, 78f, 62f, new Color(255, 226, 140), 0.8f * (1f - since / 900f));
                b.Draw(sheet, at + new Vector2(0f, HopOf(one) * -0.4f), piece, Color.White, 0f, half, scale * (since < 420f ? GameBoard.Spring(since / 420f) : 1f), SpriteEffects.None, 1f);
            }
        }

        GameBoard.Body(b, middle, new Point(104, 13), clouds, (int)(now / 210));
        for (int i = 0; i < Flowers; i++)
        {
            Vector2 at = middle + new Vector2((i - (Flowers - 1) / 2f) * 50f, 1f);
            if (i >= _lit)
            {
                BoatInk.Piece(b, BoatInk.IconBud, at, Sleeping * 0.75f, 3f);
                continue;
            }
            float since = i == _lit - 1 ? (float)(_life - _lastLitAt) : 9999f, grown = since < 380f ? GameBoard.Spring(since / 380f) : 1f;
            Color tone = BoatInk.Tones[i];
            DuoInk.Soft(b, at, 66f, 54f, tone, since < 700f ? 0.8f - since / 1400f : 0.3f);
            BoatInk.Piece(b, BoatInk.IconOpen, at, Color.Lerp(tone, Color.White, 0.15f), 3f * grown);
        }
        float hop = sinceMine is >= 0 and < 420 ? MathF.Abs(MathF.Sin((float)sinceMine * 0.015f)) * 8f * (1f - (float)sinceMine / 420f) : 0f;
        CloudMedallion.DrawSmall(b, Me, sky, clouds, middle + new Vector2(-250f, 2f), 1f, 1f, now, hop, 1.25f);
        CloudMedallion.DrawSmall(b, Who, _life - _lastLitAt < 2600 || _found > 0 && _life - _lastMetAt < 2600 ? CloudIcons.Happy : CloudIcons.Neutral, sky, clouds, middle + new Vector2(250f, 2f), 1f, 1f, now, hop, scale: 1.25f);
        return true;
    }

    private double _lastMetAt
    {
        get
        {
            double last = -99999;
            foreach (Wonder one in _wonders)
                last = Math.Max(last, one.MetAt);
            return last;
        }
    }
}
