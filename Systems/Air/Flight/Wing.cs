using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>Another plane that is up there: the one of a neighbor, or the one of somebody else who plays on this farm.</summary>
internal sealed class Wing
{
    /// <summary>From farther than this another plane is only a dot, and it is not painted.</summary>
    public const float Sight = 190f;

    public Wing(string name, VoxelModel model, Crew crew)
    {
        (Name, Model, Crew) = (name, model, crew);
    }

    /// <summary>Who drives it, as everybody calls them.</summary>
    public string Name { get; }

    public VoxelModel Model { get; }

    public Crew Crew { get; }

    public Pose Pose { get; set; }

    /// <summary>How far its propellers have turned.</summary>
    public float Prop { get; set; }

    /// <summary>How far it was in the last image; zero when it was not in it.</summary>
    public float Deep { get; private set; }

    /// <summary>How clearly its name is read, from 0 to 1: it comes and goes little by little.</summary>
    public float Shown { get; private set; }

    private CloudText? _sign;

    /// <param name="near">Closer than this to whoever looks it comes apart, so it does not cover the way.</param>
    public void Gather(Scene scene, Archipelago sky, float near = 0f)
    {
        byte around = sky.LampAt(Pose.At);
        Deep = Swarm.Add(Model, Pose, scene.Lens, Prop, scene.Dots, near: near, far: Sight, around: around);
        if (Deep <= 0f)
            return;
        if (Deep >= near)
            Crew.Sit(Model, Pose, scene.Lens, scene.Dots, false, around);
        float x = Pose.At.X + Pose.At.Z * 0.1f, y = Pose.At.Y + Pose.At.Z * 0.04f, ground = sky.TopAt(x, y);
        if (Deep < 70f && ground > Archipelago.SeaLevel + 0.1f && Pose.At.Z - ground < 26f)
            scene.Shadows.Add((new Vector3(x, y, ground + 0.02f), 2.1f));
    }

    // ------------------------------------------------------------------ its name
    /// <summary>The names of the planes that are in sight, each one over its own.</summary>
    /// <param name="far">From farther than this they are not read.</param>
    public static void DrawNames(SpriteBatch b, IEnumerable<Wing> wings, FlightView view, Archipelago sky, float far, float strength, float dt)
    {
        foreach (Wing wing in wings)
        {
            Vector3? at = wing.Deep > 0f && wing.Deep < far ? view.ToScreen(wing.Pose.At + new Vector3(0f, 0f, 2.4f)) : null;
            bool isSeen = at is { } spot && spot.X > 0f && spot.X < Game1.uiViewport.Width && spot.Y > 30f && spot.Y < Game1.uiViewport.Height && !IsHidden(sky, view.Shown, wing.Pose.At);
            wing.Shown = Math.Clamp(wing.Shown + (isSeen ? dt : -dt) * 3f, 0f, 1f);
            if (wing.Shown <= 0f || at is not { } here)
                continue;
            CloudText sign = wing._sign ??= CloudText.Fit(Game1.smallFont, wing.Name, 400);
            SkyRoom.Write(b, sign, GameBoard.Snap(new Vector2(here.X, here.Y - 14f)), Color.White, wing.Shown * strength * Math.Clamp((far - wing.Deep) / 16f, 0f, 1f));
        }
    }

    /// <summary>Whether there is a hill or a roof between whoever looks and a plane.</summary>
    private static bool IsHidden(Archipelago sky, in Lens eye, Vector3 at)
    {
        var from = new Vector3(eye.X, eye.Y, eye.High);
        for (int k = 1; k < 10; k++)
        {
            Vector3 there = Vector3.Lerp(from, at, k / 10f);
            if (sky.TopAt(there.X, there.Y) > there.Z + 0.3f)
                return true;
        }
        return false;
    }
}
