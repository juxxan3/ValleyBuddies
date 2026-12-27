using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What has been built for the planes, in the image of the sky: the hangar, the strips with their windsock, and the planes that wait on them.</summary>
internal static class Landmarks
{
    /// <summary>A great house is seen from the other side of the valley; a strip, only from its town.</summary>
    private const float FarHangar = 330f, FarStrip = 125f;

    /// <summary>Where the nose of a plane that waits points to, on the map and in the sky.</summary>
    public const float Parked = 2.55f;

    /// <summary>Where the middle of a plane is when it stands on a strip, or on one of the clouds that are tied to it.</summary>
    /// <param name="legs">From its middle to the ground, in tiles.</param>
    public static Vector3 SpotOf(Archipelago sky, Strip strip, float legs, Berth berth)
    {
        if (sky.Of(strip.Place) is not { } haven)
            return Vector3.Zero;
        Vector2 at = strip.Stand;
        float x = haven.Plot.X + at.X, y = haven.Plot.Y + at.Y, ground = haven.Shown?.HighAt(x, y) ?? 0f;
        if (!berth.Floats)
            return new Vector3(x, y, ground + strip.Rise + legs);
        // where there is no room for a strip there are trees and roofs: the rope is as long as it has to be
        float longer = MathF.Max(0f, Around(sky, x, y, 3f) + 0.9f - ground - Berths.High);
        return new Vector3(x + berth.Aside, y, ground + berth.Rise + longer + legs);
    }

    /// <summary>The highest thing that there is around a point.</summary>
    public static float Around(Archipelago sky, float x, float y, float reach)
    {
        float top = sky.TopAt(x, y);
        for (int k = 0; k < 8; k++)
        {
            (float s, float c) = MathF.SinCos(k * MathHelper.PiOver4);
            top = MathF.Max(top, sky.TopAt(x + s * reach, y + c * reach));
        }
        return top;
    }

    /// <summary>From where a plane that is on the ground is seen best: somewhere to the south of it, with the fewest trees and houses in between.</summary>
    /// <param name="away">How far whoever looks is, in tiles.</param>
    /// <returns>The angle from which it is looked at, as the heading of a lens, and how much higher than the plane the eye is.</returns>
    public static (float Angle, float Above) Outlook(Archipelago sky, Vector3 spot, float away)
    {
        List<Vector4> trees = Trees(sky, spot, away);
        (float, float) best = (0.3f, 3.4f);
        float least = float.MaxValue;
        for (int row = 0; row < 4; row++)
        {
            float above = 3.4f + row * 2.3f;
            for (int k = 0; k < 9; k++)
            {
                float angle = (k & 1) == 0 ? 0.3f + k * 0.17f : 0.13f - k * 0.17f;
                var eye = spot + new Vector3(-MathF.Sin(angle) * away, MathF.Cos(angle) * away, above);
                float cost = Hidden(sky, trees, eye, spot, angle) * 1.6f + row * 1.1f + MathF.Abs(angle) * 1.2f;
                if (cost < least)
                    (best, least) = ((angle, above), cost);
            }
        }
        return best;
    }

    /// <summary>The trees, the posts and everything else that stands around: where each one is, half of its width and how high it ends.</summary>
    private static List<Vector4> Trees(Archipelago sky, Vector3 spot, float away)
    {
        var found = new List<Vector4>();
        foreach (Haven haven in sky.All)
        {
            if (haven.Shown is not { } island || haven.Plot.Away(spot.X, spot.Y) > 0f)
                continue;
            foreach (Island.Cell cell in island.Cells)
            {
                if (Vector2.Distance(new Vector2(cell.Middle.X + island.X, cell.Middle.Y + island.Y), new Vector2(spot.X, spot.Y)) > away + cell.Radius + 4f)
                    continue;
                foreach (Piece piece in cell.Pieces)
                {
                    if (piece.Shape is Shape.Stand or Shape.Fence && piece.High > 1.2f)
                        found.Add(new Vector4(piece.X + island.X, piece.Foot + island.Y, piece.Half, piece.Base + piece.High + island.Lift));
                }
            }
        }
        return found;
    }

    /// <summary>How much there is between somebody who looks and what they look at.</summary>
    private static float Hidden(Archipelago sky, List<Vector4> trees, Vector3 eye, Vector3 spot, float angle)
    {
        (float s, float c) = MathF.SinCos(angle);
        float hidden = sky.TopAt(eye.X, eye.Y) > eye.Z - 0.8f ? 6f : 0f, far = Vector2.Distance(new Vector2(eye.X, eye.Y), new Vector2(spot.X, spot.Y));
        foreach (Vector4 tree in trees)
        {
            // from the eye: how far ahead it is, and how far from the middle of the picture
            float dx = tree.X - eye.X, dy = tree.Y - eye.Y, ahead = dx * s - dy * c, aside = MathF.Abs(dx * c + dy * s) - tree.Z;
            if (ahead < 0.4f || ahead > far - 1.2f)
                continue;
            float t = ahead / far, room = 0.5f + t * 2.6f;
            if (tree.W < MathHelper.Lerp(eye.Z, spot.Z, t) - 0.5f)
                continue;                                       // one looks over it
            if (aside < room)
                hidden += 1f + MathF.Min(2f, (room - aside) / room);
            else if (ahead < 5f && aside < ahead * 0.7f)
                hidden += 0.6f;                                 // so near that it takes up half of the picture
        }
        for (int k = 1; k <= 13; k++)
        {
            float t = k / 15f;                                  // the last steps are the strip itself
            Vector3 at = Vector3.Lerp(eye, spot, t);
            for (int side = -1; side <= 1; side++)
            {
                float off = side * (1.2f + t * 1.6f);
                if (sky.TopAt(at.X + c * off, at.Y + s * off) > at.Z + 0.1f)
                    hidden += side == 0 ? 1f : 0.55f;
            }
        }
        return hidden;
    }

    public static void Gather(Scene scene, Archipelago sky, float clock)
    {
        foreach (Haven haven in sky.All)
        {
            float away = haven.Plot.Away(scene.Lens.X, scene.Lens.Y);
            if (haven.Shown == null || away > FarHangar || Strips.At(haven.Plot.Name) is not { IsReady: true } strip || strip.Hangar == null && away > FarStrip)
                continue;
            int season = Atlas.Today(haven.Plot.Name) is { } place ? (int)place.GetSeason() : 1;
            if (strip.Hangar is { } hangar)
            {
                Stand(scene, haven, Strips.Outdoors(Fieldworks.Hangar, season), new Vector2(hangar.tileX.Value + Fieldworks.HangarCols / 2f, hangar.tileY.Value + Fieldworks.HangarRows / 2f), Fieldworks.HangarPole, clock, FarHangar);
                continue;                                       // the planes sleep inside
            }
            Place(scene, sky, haven, strip, season, clock);
            foreach (Farmer who in Berths.At(strip.Place))
            {
                if (Fleet.Current(who) is not { } own)
                    continue;
                Berth berth = Berths.Of(who);
                VoxelModel model = own.Plane.Model(own.Paint);
                Vector3 spot = SpotOf(sky, strip, model.Legs / Island.T, berth);
                Swarm.Add(model, new Pose(spot, Parked, 0f, 0f), scene.Lens, 0.4f, scene.Dots, around: sky.LampAt(spot));
                if (berth != strip.First)
                    Cushion(scene, sky, strip, berth);
            }
        }
    }

    /// <summary>A strip or a post on its island, whether it is built or only an idea. The cloud of a post is always there, waiting for somebody.</summary>
    public static void Place(Scene scene, Archipelago sky, Haven haven, Strip strip, int season, float clock)
    {
        Stand(scene, haven, Strips.Outdoors(strip.IsPost ? Fieldworks.Post : Fieldworks.Strip, season), strip.Middle, strip.IsPost ? null : Fieldworks.Pole, clock, FarStrip + 60f);
        if (strip.First.Floats)
            Cushion(scene, sky, strip, strip.First);
    }

    /// <summary>The cloud on which a plane waits, and the rope that ties it.</summary>
    /// <param name="size">How much of it there is, from 0 to 1: it comes when somebody arrives, and goes when they leave.</param>
    public static void Cushion(Scene scene, Archipelago sky, Strip strip, Berth berth, float size = 1f)
    {
        if (!berth.Floats || size < 0.05f || sky.Of(strip.Place) is not { Shown: { } island } haven)
            return;
        var pose = new Pose(SpotOf(sky, strip, 0f, berth), 0f, 0f, 0f);
        if (Swarm.Add(Fieldworks.Cushion, pose, scene.Lens, 0f, scene.Dots, size, far: FarStrip, around: sky.LampAt(pose.At)) is <= 0f or > 60f || size < 0.6f)
            return;
        float x = haven.Plot.X + strip.Middle.X, y = haven.Plot.Y + strip.Middle.Y;
        Vector3 knot = new Pose(new Vector3(x, y, island.HighAt(x, y)), 0f, 0f, 0f).On(strip.IsPost ? Fieldworks.PostKnot : Fieldworks.StripKnot);
        Swarm.Rope(pose.On(Fieldworks.CushionKnot, size), knot, Dyes.Of(Dyes.Blond, 3), Dyes.Of(Dyes.Blond, 1), scene.Lens, scene.Dots);
    }

    private static void Stand(Scene scene, Haven haven, VoxelModel model, Vector2 middle, Vector3? pole, float clock, float far)
    {
        float x = haven.Plot.X + middle.X, y = haven.Plot.Y + middle.Y;
        var pose = new Pose(new Vector3(x, y, haven.Shown!.HighAt(x, y)), 0f, 0f, 0f);
        Swarm.Add(model, pose, scene.Lens, 0f, scene.Dots, far: far);
        if (pole is { } top)
            Swarm.Add(Fieldworks.Sock((int)(clock * 5f)), new Pose(pose.On(top - new Vector3(0f, 3f, 0f)), 1.8f + MathF.Sin(clock * 0.7f) * 0.3f, 0f, 0f), scene.Lens, 0f, scene.Dots);
    }
}
