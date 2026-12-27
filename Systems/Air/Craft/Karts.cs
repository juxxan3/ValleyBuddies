using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using static ValleyBuddies.Systems.Air.Engine.Dyes;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>The wooden karts of the races: two seats, four wheels and no engine that anybody has ever found.</summary>
internal static class Karts
{
    /// <summary>The body and the trim of each kart: the first one is for the farmer.</summary>
    private static readonly (int Body, int Trim)[] Coats = { (Red, Cream), (Teal, Gold), (Gold, Violet), (Violet, Cream), (Green, Orange), (Blue, White), (Orange, Teal), (Pink, Blue), (Cream, Red), (Leaf, Gold) };

    private static readonly Dictionary<int, VoxelModel> Made = new();
    private static readonly Dictionary<Paint, VoxelModel> Painted = new();

    /// <summary>The kart of somebody, with the colors that they have chosen.</summary>
    public static VoxelModel Of(Paint paint)
    {
        lock (Made)
        {
            if (Painted.TryGetValue(paint, out VoxelModel? made))
                return made;
            if (Painted.Count > 40)
                Painted.Clear();
            return Painted[paint] = Livery.Dress(_bare ??= Carve(Livery.Body, Livery.Detail), paint, true);
        }
    }

    /// <summary>The kart as it is carved, without any paint.</summary>
    private static VoxelModel? _bare;

    public static int Count => Coats.Length;

    public static VoxelModel Of(int coat)
    {
        coat = (coat % Coats.Length + Coats.Length) % Coats.Length;
        lock (Made)
        {
            if (!Made.TryGetValue(coat, out VoxelModel? made))
                Made[coat] = made = Carve(Coats[coat].Body, Coats[coat].Trim);
            return made;
        }
    }

    /// <summary>The color with which each kart is seen in the small map.</summary>
    public static Color ToneOf(int coat) => new(Dyes.Of(Coats[(coat % Coats.Length + Coats.Length) % Coats.Length].Body, 4));

    private const int PageWide = 26, PageTall = 24;
    private static Texture2D? _portrait;

    /// <summary>The kart of the farmer, as small as the things of a backpack.</summary>
    public static Texture2D Portrait
    {
        get
        {
            if (_portrait is { IsDisposed: false })
                return _portrait;
            var page = new Miniature(PageWide, PageTall, new Point(PageWide / 2, 14));
            page.Clear();
            page.Add(Of(0), 2.2f, Vector3.Zero, scale: 0.55f);
            page.Outline();
            _portrait = new Texture2D(Game1.graphics.GraphicsDevice, PageWide, PageTall);
            _portrait.SetData(page.Page);
            return _portrait;
        }
    }

    public static void Forget()
    {
        lock (Made)
        {
            Made.Clear();
            Painted.Clear();
            _bare = null;
        }
    }

    private static VoxelModel Carve(int body, int trim)
    {
        const float a = 10.4f;
        const int p = 8;
        var c = new Carver();
        // the crate, with two stripes on its nose
        c.Hull(-15, 17, static t => (t < 0.16f ? a - 1.2f : t > 0.72f ? a - (t - 0.72f) * a * 1.5f : a, t > 0.78f ? 3.4f : t < 0.12f ? 3.6f : 4.2f, 5.2f),
            (x, y, z) => y < 3 ? (Wood, 2) : Math.Abs(x) is 4 or 5 && z > 5 && y > 5 ? (trim, 4) : (body, y > 7 ? 4 : 3));
        // where the two of them sit
        c.Cut(-p, 6, -8, p, 13, 3);
        c.Box(-p, 5, -8, p, 5, 3, Dark, 2);
        c.Box(-p - 1, 6, -10, p + 1, 12, -9, (x, y, _) => y == 12 ? (trim, 4) : (Dark, (x + y) % 4 == 0 ? 4 : 3));
        c.Box(0, 6, -8, 0, 8, 3, body, 2);
        c.Rod(new Vector3(-4, 8, 6), new Vector3(-4, 11, 4), Iron, 3);
        c.Box(-6, 11, 4, -2, 12, 4, Iron, 2);
        foreach (int side in new[] { -1, 1 })
        {
            foreach (int z in new[] { -9, 11 })
            {
                float r = z < 0 ? 5.4f : 4.4f;
                int from = side * (int)(a + (z < 0 ? 0.8f : 0f));
                for (int k = 0; k < 3; k++)
                {
                    c.Ball(from + side * k, r - 0.6f, z, 0.6f, r, r, (_, y, w) =>
                    {
                        float far = MathF.Sqrt((y - r + 0.6f) * (y - r + 0.6f) + (w - z) * (w - z));
                        return far < 1.7f ? (Gold, 4) : far > r - 1.5f ? (Iron, 1) : (Blond, 3);
                    });
                }
            }
            c.Ball(side * (a - 4.5f), 7f, 15f, 1.6f, static (_, _, _) => (Fire, 5));
        }
        c.Pair(new Vector3(a - 4f, 6, -15), new Vector3(a - 4f, 8, -19), Iron, 4, 2);
        c.Box(-(int)a + 3, 3, 16, (int)a - 3, 4, 18, trim, 3);
        c.Box(-3, 9, -16, 3, 13, -16, White, 4);
        return new VoxelModel
        {
            Body = c.Finish(), Seat = new Vector3(-4f, 6f, -4f), Second = new Vector3(4.4f, 6f, -4f),
            Tips = new[] { new Vector3(-a, 1f, -11f), new Vector3(a, 1f, -11f) },
            Lamps = new[] { new Vector3(-a + 4.5f, 7f, 17f), new Vector3(a - 4.5f, 7f, 17f) }
        }.Lit(18f);
    }
}
