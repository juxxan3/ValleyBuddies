using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Walking;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The boats of the others. Only the computer of whoever rows plays the game; the rest are told how the boat looks, draw it
/// under that farmer with its trail of lights, and the one of the host keeps the companion on their seat.
/// </summary>
internal static class BoatShare
{
    /// <summary>What changes in a boat, for the computers of the other players.</summary>
    public sealed class Note
    {
        public string Who { get; set; } = string.Empty;
        public int Side { get; set; }
        public int Lit { get; set; }
        public float Lift { get; set; }
        public bool Rows { get; set; }
        public bool Sings { get; set; }
        public bool Shines { get; set; }
        public bool Ends { get; set; }

        internal bool IsLike(Note other) => Who == other.Who && Side == other.Side && Lit == other.Lit && Rows == other.Rows && Sings == other.Sings && Shines == other.Shines && Ends == other.Ends;
    }

    private sealed class Boat
    {
        public Note Last = new();
        public ulong Until, Ticked;
        public Vector2 At, Was;
        public double Life, Stroke = -1, SingsAt = -1;
        public bool IsKnown;
        public readonly List<Vector2> Path = new();
        public readonly Vector2[] Flowers = new Vector2[Many];
        public readonly BoatWake Wake = new();
        public int Floating;
    }

    private const int Many = 7;
    private const ulong Lasts = 240, Again = 60;
    private const double StrokeMs = 880, LiftFrom = 19600, LiftEvery = 560;

    private static readonly Dictionary<long, Boat> Boats = new();
    private static readonly List<long> Gone = new();
    private static readonly PerScreen<(Note? Last, ulong Sent)> Told = new();

    internal static void Initialize() => TogetherPost.On<Note>("Boat", (from, note) =>
    {
        if (note.Ends)
        {
            if (Boats.Remove(from, out Boat? old))
                Let(from, old);
            return;
        }
        if (!Boats.TryGetValue(from, out Boat? boat))
            Boats[from] = boat = new Boat();
        if (note.Rows && !boat.Last.Rows && boat.Stroke < 0)
            boat.Stroke = 0;
        if (note.Sings && !boat.Last.Sings)
            boat.SingsAt = boat.Life;
        boat.Last = note;
        boat.Until = ModEntry.CurrentTick + Lasts;
    });

    /// <summary>The others hear of it when something changes, and now and then so they know that it is still there.</summary>
    internal static void Tell(BoatGame game, bool ends)
    {
        if (!Context.IsMultiplayer)
            return;
        ulong tick = ModEntry.CurrentTick;
        Note note = game.ForTheOthers(ends);
        (Note? last, ulong sent) = Told.Value;
        if (last != null && last.IsLike(note) && tick < sent + Again)
            return;
        TogetherPost.Send("Boat", note);
        Told.Value = (ends ? null : note, tick);
    }

    // ------------------------------------------------------------------ their life here
    internal static void Tick()
    {
        if (Boats.Count == 0)
            return;
        ulong tick = ModEntry.CurrentTick;
        double ms = Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds, 0, 50);
        foreach ((long id, Boat boat) in Boats)
        {
            if (tick >= boat.Until || Game1.GetPlayer(id, onlyOnline: true) is not { } farmer)
            {
                Gone.Add(id);
                continue;
            }
            // with two players on one computer this comes twice
            if (boat.Ticked == tick)
                continue;
            boat.Ticked = tick;
            Move(boat, farmer, ms);
        }
        foreach (long id in Gone)
        {
            if (Boats.Remove(id, out Boat? old))
                Let(id, old);
        }
        Gone.Clear();
    }

    private static void Move(Boat boat, Farmer farmer, double ms)
    {
        float s = (float)ms / 1000f;
        boat.Life += ms;
        (Vector2 mine, _, Vector2 theirs, int facing) = BoatInk.Seats(boat.Last.Side);
        Vector2 goal = Trail.FeetOf(farmer) - mine;
        if (!boat.IsKnown || Vector2.Distance(goal, boat.At) > 400f)
        {
            boat.IsKnown = true;
            boat.At = boat.Was = goal;
            boat.Path.Clear();
            boat.Path.Add(goal);
        }
        boat.At += (goal - boat.At) * 0.35f;
        if (Vector2.DistanceSquared(boat.Path[^1], boat.At) >= 64f)
        {
            boat.Path.Add(boat.At);
            if (boat.Path.Count > 260)
                boat.Path.RemoveRange(0, 60);
        }
        if (boat.Stroke >= 0 && (boat.Stroke += ms / StrokeMs) >= 1)
            boat.Stroke = boat.Last.Rows ? 0 : -1;
        boat.Wake.Tick(boat.At, boat.Last.Side, ms > 0 ? (boat.At - boat.Was) / Math.Max(0.001f, s) : Vector2.Zero, ms, boat.Life);
        boat.Was = boat.At;

        for (int i = 0; i < boat.Last.Lit && i < Many; i++)
        {
            if (i >= boat.Floating)
            {
                boat.Flowers[i] = boat.At;
                boat.Floating = i + 1;
            }
            Vector2? there = boat.Last.Sings ? boat.At + new Vector2(MathF.Cos(i * MathF.Tau / Many + (float)boat.Life * 0.00016f) * 236f, MathF.Sin(i * MathF.Tau / Many + (float)boat.Life * 0.00016f) * 142f + 14f) : Behind(boat, 172f + i * 74f);
            if (there is { } spot)
                boat.Flowers[i] += (spot - boat.Flowers[i]) * (1f - MathF.Exp(-s * 2.4f));
        }

        if (Game1.getCharacterFromName(boat.Last.Who, mustBeVillager: false) is not { } who || !ReferenceEquals(who.currentLocation, farmer.currentLocation))
            return;
        if (Context.IsMainPlayer)
        {
            who.Position += boat.At + theirs + new Vector2(0f, Bob(boat)) - Trail.FeetOf(who);
            if (who.FacingDirection != facing)
                who.faceDirection(facing);
        }
        who.drawOffset = new Vector2(0f, -boat.Last.Lift);
    }

    private static float Bob(Boat boat) => MathF.Round(MathF.Sin((float)boat.Life * 0.0021f) * 3f);

    private static Vector2? Behind(Boat boat, float far)
    {
        Vector2 from = boat.At;
        for (int i = boat.Path.Count - 1; i >= 0; i--)
        {
            float step = Vector2.Distance(from, boat.Path[i]);
            if (step >= far && step > 0.01f)
                return Vector2.Lerp(from, boat.Path[i], far / step);
            far -= step;
            from = boat.Path[i];
        }
        return null;
    }

    private static void Let(long id, Boat boat)
    {
        Game1.currentLightSources.Remove("juxxan.valleybuddies_BoatLamp" + id);
        if (Game1.getCharacterFromName(boat.Last.Who, mustBeVillager: false) is { } who)
            who.drawOffset = Vector2.Zero;
    }

    internal static void Forget()
    {
        foreach ((long id, Boat boat) in Boats)
            Let(id, boat);
        Boats.Clear();
        Told.ResetAllScreens();
    }

    // ------------------------------------------------------------------ how they are seen
    internal static void Draw(SpriteBatch b)
    {
        foreach ((long id, Boat boat) in Boats)
        {
            if (!boat.IsKnown || id == Game1.player.UniqueMultiplayerID || Game1.GetPlayer(id, onlyOnline: true) is not { } farmer || !ReferenceEquals(farmer.currentLocation, Game1.currentLocation))
                continue;
            Vector2 corner = new(Game1.viewport.X, Game1.viewport.Y);
            Note note = boat.Last;
            boat.Wake.Draw(b, boat.Life, BoatWater.Of(farmer.currentLocation));
            for (int i = 0; i < boat.Floating; i++)
            {
                float up = note.Sings ? (float)Math.Max(0, (boat.Life - boat.SingsAt - LiftFrom - i * LiftEvery) * 0.05) : 0f, left = Math.Clamp(1.9f - up / 330f, 0f, 1f);
                Vector2 at = boat.Flowers[i] - corner;
                Color tone = BoatInk.Tones[i];
                BoatInk.Light(b, at + new Vector2(0f, 6f), 164f, 96f, tone, (note.Shines ? 0.75f : 0.5f) * Math.Max(0f, 1f - up / 240f), 0.0000029f);
                BoatInk.Flower(b, at + new Vector2(0f, 14f - up), 2, Color.Lerp(tone, Color.White, 0.12f) * left, (int)(boat.Life / 130 + i * 2), Math.Clamp((boat.Flowers[i].Y + 4f) / 10000f, 0.00001f, 0.99f), 4f, left, hasLeaf: up <= 0f);
            }
            int oars = note.Sings || boat.Stroke < 0 ? 7 : boat.Stroke < 0.44 ? Math.Min(4, (int)(boat.Stroke / 0.44 * 5)) : 5 + Math.Min(2, (int)((boat.Stroke - 0.44) / 0.56 * 3));
            Color band = Game1.getCharacterFromName(note.Who, mustBeVillager: false) is { } who ? GameBoard.TheirTone(who) : Color.White;
            BoatInk.Draw(b, boat.At - corner + new Vector2(0f, Bob(boat)), boat.At.Y, note.Side, oars, note.Shines, band);
            if (note.Shines)
                Game1.currentLightSources["juxxan.valleybuddies_BoatLamp" + id] = new LightSource("juxxan.valleybuddies_BoatLamp" + id, 4, boat.At - new Vector2(0f, 50f), 2.6f, new Color(12, 52, 108));
        }
    }
}
