using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The clouds that go around on their own between the islands. The sky is a grid, each square has its cloud or has none, and
/// all of them go slowly to the east: whoever comes back finds them a little farther.
/// </summary>
internal static class Loose
{
    private const float Side = 58f, Sight = 260f;

    [ThreadStatic]
    private static List<Piece>? _pool;

    public static void Gather(Scene scene, float clock)
    {
        List<Piece> pool = _pool ??= new List<Piece>();
        int used = 0;
        float drift = clock * 0.8f, x0 = scene.Lens.X - drift, y0 = scene.Lens.Y;
        int cx = (int)MathF.Floor(x0 / Side), cy = (int)MathF.Floor(y0 / Side), reach = (int)(Sight / Side) + 1;
        Picture[] puffs = CloudStuff.Puffs;
        for (int j = cy - reach; j <= cy + reach; j++)
        {
            for (int i = cx - reach; i <= cx + reach; i++)
            {
                float dice = Grain.Dice(i * 3 + 900, j * 5 + 700);
                if (dice > 0.62f)
                    continue;
                float x = (i + Grain.Dice(i, j + 311)) * Side + drift, y = (j + Grain.Dice(i + 173, j)) * Side, high = 11f + Grain.Dice(j, i + 59) * 30f;
                float dx = x - scene.Lens.X, dy = y - scene.Lens.Y;
                if (dx * dx + dy * dy > Sight * Sight || dx * scene.Lens.AheadX + dy * scene.Lens.AheadY < -14f)
                    continue;
                // three puffs make a cloud
                int seed = i * 7 + j * 13;
                for (int k = 0; k < 3; k++)
                {
                    if (used == pool.Count)
                        pool.Add(new Piece { Shape = Shape.Cloud });
                    Piece piece = pool[used++];
                    Picture art = puffs[((seed + k * 5) % puffs.Length + puffs.Length) % puffs.Length];
                    float half = (k == 0 ? 6.5f : 4.4f) + dice * 5f;
                    (piece.Art, piece.Half, piece.High, piece.Flip) = (art, half, half * 2f * art.Tall[0] / art.Wide[0], ((seed + k) & 1) == 0);
                    (piece.X, piece.Foot, piece.Base) = (x + (k == 1 ? -1f : k == 2 ? 1f : 0f) * half * 1.1f, y + (k - 1) * 1.7f, high + (k == 0 ? 0f : -0.8f));
                    // the one that is about to be crossed comes apart, so it hides nothing
                    float near = MathF.Sqrt(dx * dx + dy * dy);
                    piece.Veil = (byte)Math.Clamp((24f - near) / 12f * 16f, 0f, 16f);
                    if (piece.Veil < 16)
                        scene.Clouds.Add(piece);
                    else
                        used--;
                }
            }
        }
    }
}
