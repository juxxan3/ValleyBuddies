using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Execution;

/// <summary>
/// The seated pose of a companion who rides. Villagers have no riding frames, so a copy of their own sheet is made
/// in memory in which the sixteen walking frames are redrawn sitting: the body as it is and the legs folded with
/// the villager's own pixels (to the front when seen from the side, apart when seen from the front or from behind).
/// The copy is worn only while riding and thrown away afterwards; the villager's files are never touched.
/// </summary>
public sealed partial class NpcActionExecutor
{
    private const int PoseFrameWide = 16, PoseFrameTall = 32, PoseLegRows = 6;

    /// <summary>Puts the seated sheet on the companion, making it again if the game gave them another outfit meanwhile.</summary>
    private static bool WearSeatedPose(RideState ride, NPC npc)
    {
        AnimatedSprite? sprite = npc.Sprite;
        if (sprite == null || sprite.SpriteWidth != PoseFrameWide || sprite.SpriteHeight != PoseFrameTall)
            return false;
        Texture2D? worn = sprite.Texture;
        if (worn == null)
            return false;
        if (ride.Pose != null && ReferenceEquals(worn, ride.Pose))
            return true;

        // Anything else on the sprite is the villager's real sheet (first time, or a new outfit): sit that one down.
        Texture2D? seated = BakeSeatedSheet(worn);
        if (seated == null)
            return false;
        ride.Pose?.Dispose();
        ride.Pose = seated;
        sprite.spriteTexture = seated;
        return true;
    }

    /// <summary>Gives the companion their own sheet back: the game loads it again by its name.</summary>
    private static void DropSeatedPose(RideState ride, NPC? npc)
    {
        if (ride.Pose == null)
            return;
        if (npc?.Sprite != null && ReferenceEquals(npc.Sprite.spriteTexture, ride.Pose))
        {
            npc.Sprite.loadedTexture = null;
            npc.Sprite.UpdateSourceRect();
        }

        ride.Pose.Dispose();
        ride.Pose = null;
    }

    /// <summary>A copy of a villager sheet with its first four rows (down, right, up, left) redrawn seated.</summary>
    private static Texture2D? BakeSeatedSheet(Texture2D source)
    {
        int wide = source.Width, tall = source.Height;
        if (wide < PoseFrameWide * 4 || tall < PoseFrameTall * 3 || wide > 512 || tall > 2048)
            return null;

        var pixels = new Color[wide * tall];
        source.GetData(pixels);
        var frame = new Color[PoseFrameWide * PoseFrameTall];
        var seated = new Color[PoseFrameWide * PoseFrameTall];
        int rows = Math.Min(4, tall / PoseFrameTall);
        for (int row = 0; row < rows; row++)
        {
            // Standing frame of this direction: the first of its row.
            for (int y = 0; y < PoseFrameTall; y++)
                Array.Copy(pixels, ((row * PoseFrameTall) + y) * wide, frame, y * PoseFrameWide, PoseFrameWide);
            int lean = row switch { 1 => 1, 3 => -1, _ => 0 };
            if (!SitFrame(frame, seated, lean))
                continue;
            for (int column = 0; column < 4; column++)
            {
                for (int y = 0; y < PoseFrameTall; y++)
                    Array.Copy(seated, y * PoseFrameWide, pixels, ((row * PoseFrameTall) + y) * wide + (column * PoseFrameWide), PoseFrameWide);
            }
        }

        var baked = new Texture2D(source.GraphicsDevice, wide, tall);
        baked.SetData(pixels);
        return baked;
    }

    /// <summary>
    /// Redraws one standing frame seated. <paramref name="lean"/> is 1 or -1 for a side view (the way the knees point)
    /// and 0 for front and back. The body keeps every pixel; only the six rows of the legs are folded.
    /// </summary>
    private static bool SitFrame(Color[] from, Color[] to, int lean)
    {
        int bottom = -1;
        for (int y = PoseFrameTall - 1; y >= 0 && bottom < 0; y--)
        {
            for (int x = 0; x < PoseFrameWide; x++)
            {
                if (from[(y * PoseFrameWide) + x].A > 0)
                {
                    bottom = y;
                    break;
                }
            }
        }

        if (bottom < PoseLegRows + 8)
            return false;

        Array.Clear(to, 0, to.Length);
        int hip = bottom - PoseLegRows;                         // last row of the body
        // The body drops by the two rows the folded legs no longer need, so the feet stay where the feet were.
        const int drop = 2;
        for (int y = 0; y <= hip; y++)
        {
            int target = y + drop;
            if (target < PoseFrameTall)
                Array.Copy(from, y * PoseFrameWide, to, target * PoseFrameWide, PoseFrameWide);
        }

        if (lean != 0)
        {
            // From the side: two rows of thigh pushed towards the knee, then shin and shoe hanging from the knee.
            CopyRowShifted(from, hip + 1, to, hip + drop + 1, lean * 1, stretch: lean);
            CopyRowShifted(from, hip + 2, to, hip + drop + 2, lean * 2, stretch: lean);
            CopyRowShifted(from, bottom - 1, to, hip + drop + 3, lean * 3, stretch: 0);
            CopyRowShifted(from, bottom, to, hip + drop + 4, lean * 3, stretch: 0);
        }
        else
        {
            // From the front or from behind: the legs open around the mount, one to each side.
            CopyRowSpread(from, hip + 1, to, hip + drop + 1, 1);
            CopyRowSpread(from, hip + 3, to, hip + drop + 2, 2);
            CopyRowSpread(from, bottom - 1, to, hip + drop + 3, 2);
            CopyRowSpread(from, bottom, to, hip + drop + 4, 2);
        }

        return true;
    }

    /// <summary>Copies one row moved sideways. With <paramref name="stretch"/> the row also grows one pixel that way, so the thigh has length.</summary>
    private static void CopyRowShifted(Color[] from, int fromRow, Color[] to, int toRow, int shift, int stretch)
    {
        if (fromRow < 0 || fromRow >= PoseFrameTall || toRow < 0 || toRow >= PoseFrameTall)
            return;
        int first = -1, last = -1;
        for (int x = 0; x < PoseFrameWide; x++)
        {
            Color pixel = from[(fromRow * PoseFrameWide) + x];
            if (pixel.A == 0)
                continue;
            if (first < 0)
                first = x;
            last = x;
            int target = x + shift;
            if (target >= 0 && target < PoseFrameWide)
                to[(toRow * PoseFrameWide) + target] = pixel;
        }

        if (stretch == 0 || first < 0)
            return;
        // The outline pixel moves one further and the pixel next to it fills the gap.
        int edge = stretch > 0 ? last : first;
        int inner = edge - stretch;
        int outer = edge + shift + stretch;
        if (outer < 0 || outer >= PoseFrameWide || inner < 0 || inner >= PoseFrameWide)
            return;
        to[(toRow * PoseFrameWide) + outer] = from[(fromRow * PoseFrameWide) + edge];
        Color fill = from[(fromRow * PoseFrameWide) + inner];
        if (fill.A > 0)
            to[(toRow * PoseFrameWide) + edge + shift] = fill;
    }

    /// <summary>Copies one row with its left half moved left and its right half moved right.</summary>
    private static void CopyRowSpread(Color[] from, int fromRow, Color[] to, int toRow, int apart)
    {
        if (fromRow < 0 || fromRow >= PoseFrameTall || toRow < 0 || toRow >= PoseFrameTall)
            return;
        const int middle = PoseFrameWide / 2;
        for (int x = 0; x < PoseFrameWide; x++)
        {
            Color pixel = from[(fromRow * PoseFrameWide) + x];
            if (pixel.A == 0)
                continue;
            int target = x < middle ? x - apart : x + apart;
            if (target >= 0 && target < PoseFrameWide)
                to[(toRow * PoseFrameWide) + target] = pixel;
        }
    }
}
