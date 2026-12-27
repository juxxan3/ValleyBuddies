using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The players of the farm see each other in the air. Each one tells the others, ten times a second, where their plane is: counted
/// from the nearest place, because not everybody has to have the islands in the same spot of the sky.
/// </summary>
internal static class Relay
{
    /// <summary>What is told of a plane.</summary>
    public sealed class Post
    {
        public string Near { get; set; } = string.Empty;
        public float X { get; set; }
        public float Y { get; set; }
        public float High { get; set; }
        public float Heading { get; set; }
        public float Pitch { get; set; }
        public float Roll { get; set; }
        public float Speed { get; set; }
        public string Plane { get; set; } = string.Empty;
        public int Main { get; set; }
        public int Trim { get; set; }
        public int Extra { get; set; }
        public string? Mate { get; set; }

        /// <summary>The flight is over.</summary>
        public bool Over { get; set; }
    }

    private const string Kind = "Air";
    private const double Every = 100, Forgotten = 3500;

    /// <summary>The last that is known of each player. The screens of one computer share it.</summary>
    private static readonly Dictionary<long, (Post Post, double At)> Heard = new();

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Initialize() => TogetherPost.On<Post>(Kind, static (from, post) => Heard[from] = (post, Now));

    internal static void Forget() => Heard.Clear();

    /// <summary>Tells the others where this plane is.</summary>
    /// <param name="waits">It is still, because whoever flies is looking at something else.</param>
    /// <param name="told">When it was told the last time.</param>
    internal static void Tell(Trip trip, bool waits, ref double told)
    {
        if (!Context.IsMultiplayer || Now - told < Every)
            return;
        told = Now;
        Vector3 at = trip.Plane.At;
        if (trip.Sky.Nearest(at.X, at.Y, out _) is not { } near)
            return;
        Pose pose = trip.Plane.Pose;
        Send(new Post
        {
            Near = near.Plot.Name, X = at.X - near.Plot.X, Y = at.Y - near.Plot.Y, High = at.Z, Heading = pose.Heading, Pitch = pose.Pitch, Roll = pose.Roll, Speed = waits ? 0f : trip.Plane.Speed,
            Plane = trip.Plane.Plane.Id, Main = trip.Paint.Main, Trim = trip.Paint.Trim, Extra = trip.Paint.Extra, Mate = trip.Mate?.Name
        });
    }

    internal static void Goodbye()
    {
        if (Context.IsMultiplayer && Context.IsWorldReady)
            Send(new Post { Over = true });
    }

    /// <summary>Whoever goes along in a kart is not where the game has them: the others are told so now and then.</summary>
    internal static void Take(NPC mate, ref double told)
    {
        if (!Context.IsMultiplayer || Now - told < 1000)
            return;
        told = Now;
        Send(new Post { Mate = mate.Name });
    }

    private static void Send(Post post)
    {
        Heard[Game1.player.UniqueMultiplayerID] = (post, Now);
        TogetherPost.Send(Kind, post);
    }

    /// <summary>Whether a neighbor went up with another player: on the ground there is only a cloud that keeps their place.</summary>
    internal static bool IsAway(NPC who)
    {
        if (Heard.Count == 0)
            return false;
        foreach ((long id, (Post post, double at)) in Heard)
        {
            if (!post.Over && post.Mate == who.Name && id != Game1.player.UniqueMultiplayerID && Now - at < Forgotten)
                return true;
        }
        return false;
    }

    /// <summary>Whether anybody of this farm has flown today: if not, nobody has to look for whoever went along.</summary>
    internal static bool HasNews => Heard.Count > 0;

    /// <summary>The planes of the others, as one trip sees them.</summary>
    internal sealed class Friends
    {
        private sealed class Ghost
        {
            public Wing Wing = null!;
            public string Look = string.Empty;
            public Vector3 At;
            public float Heading, Pitch, Roll, Rest;
            public bool Fresh = true;
        }

        /// <summary>From how near two players say hello to each other, and how long it takes until they do it again, in seconds.</summary>
        private const float Hello = 44f, Again = 100f;

        private readonly Dictionary<long, Ghost> _all = new();

        /// <summary>The nearest of them, from a point and not farther than some tiles.</summary>
        public (long Id, string Name)? Near(Vector3 at, float reach)
        {
            (long, string)? best = null;
            foreach ((long id, Ghost ghost) in _all)
            {
                float away = Vector3.Distance(ghost.At, at);
                if (away < reach)
                    (best, reach) = ((id, ghost.Wing.Name), away);
            }
            return best;
        }

        public IEnumerable<Wing> Wings => _all.Values.Select(static each => each.Wing);

        public void Step(Trip trip, float dt)
        {
            if (Heard.Count == 0 && _all.Count == 0)
                return;
            double now = Now;
            foreach ((long id, (Post post, double told)) in Heard)
            {
                if (id == trip.Me.UniqueMultiplayerID)
                    continue;
                if (post.Over || now - told > Forgotten || trip.Sky.Of(post.Near) is not { } near || Game1.GetPlayer(id) is not { } who)
                {
                    _all.Remove(id);
                    continue;
                }
                string look = $"{post.Plane}:{post.Main},{post.Trim},{post.Extra},{post.Mate}";
                if (!_all.TryGetValue(id, out Ghost? ghost) || ghost.Look != look)
                {
                    Plane plane = Fleet.Of(post.Plane);
                    NPC? mate = post.Mate == null ? null : Game1.getCharacterFromName(post.Mate, mustBeVillager: false) ?? Neighbors.Likeness(post.Mate);
                    _all[id] = ghost = new Ghost { Look = look, Wing = new Wing(who.Name, plane.Model(new Paint(post.Main, post.Trim, Paint.Clean(post.Extra))), new Crew(who, mate)) };
                }

                // between two notes it goes on as it was going, and what was wrong is put right little by little
                float late = (float)Math.Min(0.6, (now - told) / 1000);
                var ahead = new Vector3(MathF.Sin(post.Heading) * MathF.Cos(post.Pitch), -MathF.Cos(post.Heading) * MathF.Cos(post.Pitch), MathF.Sin(post.Pitch));
                Vector3 goal = new Vector3(near.Plot.X + post.X, near.Plot.Y + post.Y, post.High) + ahead * (post.Speed * late);
                float ease = ghost.Fresh || Vector3.Distance(goal, ghost.At) > 40f ? 1f : Flyer.Ease(dt, 9f);
                ghost.Fresh = false;
                ghost.At += (goal - ghost.At) * ease;
                ghost.Heading += MathHelper.WrapAngle(post.Heading - ghost.Heading) * ease;
                ghost.Pitch += (post.Pitch - ghost.Pitch) * ease;
                ghost.Roll += MathHelper.WrapAngle(post.Roll - ghost.Roll) * ease;
                ghost.Wing.Pose = new Pose(ghost.At, ghost.Heading, ghost.Pitch, ghost.Roll);
                ghost.Wing.Prop += dt * (22f + post.Speed);
                ghost.Rest = MathF.Max(0f, ghost.Rest - dt);
                if (ghost.Rest > 0f || ghost.Wing.Deep <= 0f || trip.IsLanding || Vector3.Distance(ghost.At, trip.Plane.At) > Hello)
                    continue;
                ghost.Rest = Again;
                trip.Meet(ghost.Wing.Name, false);
            }
        }

        /// <summary>The game draws each farmer once for each side, while something is being drawn.</summary>
        public void Sketch(SpriteBatch b)
        {
            foreach (Ghost ghost in _all.Values)
            {
                if (ghost.Wing.Crew.Ready)
                    continue;
                ghost.Wing.Crew.Sketch(b);
                return;
            }
        }
    }
}
