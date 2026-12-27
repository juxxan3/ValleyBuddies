using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Duo;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>
/// The other players, for whoever drives: the ones who are on foot and the ones who have a kart too. The game can only draw a farmer
/// while it is drawing, so their pictures are taken one by one.
/// </summary>
internal sealed class Walkers
{
    /// <summary>The picture of a farmer for each side from which they are seen: their back, looking right, their face and looking left.</summary>
    private static readonly (int Picture, int Facing, bool Flip)[] Poses = { (12, 0, false), (6, 1, false), (0, 2, false), (6, 3, true) };

    private sealed class One
    {
        public readonly Picture?[] Sides = new Picture?[4];
        public readonly Piece Piece = new() { Shape = Shape.Stand };
        public Crew Crew = null!;
        public int Tries;
    }

    private readonly Dictionary<long, One> _all = new();

    /// <summary>Another player as the one who drives a kart, once their pictures are taken.</summary>
    public Crew? CrewOf(Farmer who) => _all.TryGetValue(who.UniqueMultiplayerID, out One? one) && one.Crew.Ready ? one.Crew : null;

    /// <summary>One picture in each frame, of whoever does not have all of theirs.</summary>
    public void Sketch(SpriteBatch b, GameLocation place, Farmer me)
    {
        foreach (Farmer who in place.farmers)
        {
            if (ReferenceEquals(who, me))
                continue;
            if (!_all.TryGetValue(who.UniqueMultiplayerID, out One? one))
                _all[who.UniqueMultiplayerID] = one = new One { Crew = new Crew(who, null) };
            if (!one.Crew.Ready)
            {
                one.Crew.Sketch(b);
                return;
            }
            int side = Array.FindIndex(one.Sides, static each => each == null);
            if (side < 0 || one.Tries > 40)
                continue;
            one.Tries++;
            (int picture, int facing, bool flip) = Poses[side];
            if (DuoFace.Small(b, who, picture, facing, flip, ModEntry.ModMonitor) is { } small)
                one.Sides[side] = Whole(small, who);
            return;
        }
    }

    /// <summary>The picture ends at the belt, so the legs are put under it: they are no more than a few dots.</summary>
    private static Picture Whole(DuoFace.Art half, Farmer who)
    {
        const int legs = 9;
        int wide = half.Wide, tall = half.Tall + legs, middle = wide / 2;
        var art = new uint[wide * tall];
        for (int k = 0; k < half.Pixels.Length; k++)
            art[k] = half.Pixels[k].PackedValue;
        uint cloth = who.GetPantsColor().PackedValue | 0xff000000u;
        for (int y = half.Tall - 1; y < tall; y++)
        {
            for (int x = middle - 4; x < middle + 4; x++)
            {
                if (y > half.Tall + 1 && x == middle || art[y * wide + x] >> 24 > 128)
                    continue;
                bool isEdge = x == middle - 4 || x == middle + 3 || y == tall - 1;
                art[y * wide + x] = y >= tall - 3 ? Dyes.Of(Dyes.Dark, isEdge ? 0 : 2) : isEdge ? Ink.Shade(cloth, 130) : cloth;
            }
        }
        return new Picture(art, wide, tall);
    }

    /// <summary>Whoever is on foot stands where the game says.</summary>
    public void Gather(GameLocation place, Farmer me, Chase chase, Scene scene)
    {
        int quarter = (int)MathF.Round(scene.Lens.Heading / MathHelper.PiOver2) & 3;
        foreach (Farmer who in place.farmers)
        {
            if (ReferenceEquals(who, me) || FlightHost.IsFlying(who) || !_all.TryGetValue(who.UniqueMultiplayerID, out One? one) || one.Sides[(who.FacingDirection - quarter + 4) & 3] is not { } art)
                continue;
            Vector2 at = who.getStandingPosition() / 64f;
            Island island = chase.Island;
            Piece piece = one.Piece;
            (piece.Art, piece.X, piece.Foot, piece.Half, piece.High) = (art, island.X + at.X, island.Y + at.Y + 0.25f, art.Wide[0] / 2f / Island.T, art.Tall[0] / (float)Island.T);
            piece.Base = island.HighAt(piece.X, piece.Foot - 0.1f);
            scene.Folk.Add(piece);
        }
    }
}
