using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// Where a dye is mixed: a ribbon with the whole rainbow, a field that goes from pale to strong and from dark to light, and
/// six drops that push a color a little to one side.
/// </summary>
internal sealed class MixingBowl : IDisposable
{
    internal const int FieldWide = 58, FieldTall = 38, RibbonWide = 86;

    /// <summary>Where the red of a fire and the blue of the sea are in the rainbow.</summary>
    private const float Warm = 0.07f, Cool = 0.58f;

    private Texture2D? _field, _ribbon;
    private float _fieldOf = -1f;

    internal float Hue { get; private set; }

    /// <summary>From pale (0) to strong (1).</summary>
    internal float Strength { get; private set; }

    /// <summary>From dark (0) to light (1).</summary>
    internal float Light { get; private set; }

    internal Color Now => Of(Hue, Strength, Light);

    /// <summary>Puts a dye in the bowl. A gray has no place in the rainbow: the ribbon stays where it was.</summary>
    internal void Take(Color color)
    {
        if (color == Now)
            return;
        Vector3 v = BodyTones.Hsv(color);
        if (v.Y > 0.02f && v.Z > 0.02f)
            Hue = v.X;
        (Strength, Light) = (v.Y, v.Z);
    }

    internal void PickHue(float along) => Hue = Math.Clamp(along, 0f, 0.999f);

    internal void PickTone(float strength, float light) => (Strength, Light) = (Math.Clamp(strength, 0f, 1f), Math.Clamp(light, 0f, 1f));

    /// <summary>The six drops: darker, lighter, warmer, cooler, softer and the color that sits in front of it.</summary>
    internal static Color Drop(Color color, int which)
    {
        Vector3 v = BodyTones.Hsv(color);
        return which switch
        {
            0 => Of(v.X, Math.Min(1f, v.Y * 1.05f + 0.01f), v.Z * 0.8f),
            1 => Of(v.X, v.Y * 0.84f, Math.Min(1f, v.Z * 1.08f + 0.07f)),
            2 => Of(Towards(v.X, Warm), Math.Max(v.Y, 0.14f), v.Z),
            3 => Of(Towards(v.X, Cool), Math.Max(v.Y, 0.14f), v.Z),
            4 => Of(v.X, v.Y * 0.72f, v.Z),
            _ => Of((v.X + 0.5f) % 1f, v.Y, v.Z),
        };

        static float Towards(float hue, float goal)
        {
            float way = goal - hue;
            if (way > 0.5f)
                way -= 1f;
            else if (way < -0.5f)
                way += 1f;
            return (hue + Math.Clamp(way, -0.045f, 0.045f) + 1f) % 1f;
        }
    }

    internal static Color Of(float hue, float strength, float light)
    {
        float h = hue * 6f, part = h - MathF.Floor(h), low = light * (1f - strength), down = light * (1f - strength * part), up = light * (1f - strength * (1f - part));
        (float r, float g, float b) = ((int)MathF.Floor(h) % 6) switch
        {
            0 => (light, up, low),
            1 => (down, light, low),
            2 => (low, light, up),
            3 => (low, down, light),
            4 => (up, low, light),
            _ => (light, low, down),
        };
        return new Color((int)MathF.Round(r * 255f), (int)MathF.Round(g * 255f), (int)MathF.Round(b * 255f), 255);
    }

    internal Texture2D Ribbon
    {
        get
        {
            if (_ribbon == null)
            {
                var pixels = new Color[RibbonWide];
                for (int x = 0; x < RibbonWide; x++)
                    pixels[x] = Of((x + 0.5f) / RibbonWide, 0.78f, 0.95f);
                _ribbon = CraftRegistry.ToTexture(pixels, RibbonWide, 1);
            }
            return _ribbon;
        }
    }

    internal Texture2D Field
    {
        get
        {
            if (_field != null && _fieldOf == Hue)
                return _field;
            _field ??= new Texture2D(Game1.graphics.GraphicsDevice, FieldWide, FieldTall);
            _fieldOf = Hue;
            var pixels = new Color[FieldWide * FieldTall];
            for (int y = 0; y < FieldTall; y++)
            {
                for (int x = 0; x < FieldWide; x++)
                    pixels[y * FieldWide + x] = Of(Hue, x / (FieldWide - 1f), 1f - y / (FieldTall - 1f));
            }
            _field.SetData(pixels);
            return _field;
        }
    }

    public void Dispose()
    {
        _field?.Dispose();
        _ribbon?.Dispose();
        _field = _ribbon = null;
    }
}
