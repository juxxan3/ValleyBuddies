using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Land;
using ValleyBuddies.Systems.Duo;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// Who sits in a plane, seen from each side: the farmer with the clothes of today and, next to them, whoever goes along. When
/// nobody does, it is the cloud with the straw hat, that never says no to a flight.
/// </summary>
internal sealed class Crew
{
    /// <summary>A drawing of somebody from the hat to the belt.</summary>
    private readonly record struct Bust(uint[] Art, int Wide, int Rows);

    /// <summary>The picture of the farmer for each side from which they are seen: their back, looking right, their face and looking left.</summary>
    private static readonly (int Picture, int Facing, bool Flip)[] Poses = { (12, 0, false), (6, 1, false), (0, 2, false), (6, 3, true) };

    private readonly Bust?[] _me = new Bust?[4], _mate = new Bust?[4];
    private readonly Farmer? _farmer;
    private int _tries;

    public NPC? Mate { get; }

    public Crew(Farmer farmer, NPC? mate)
    {
        (_farmer, Mate) = (farmer, mate);
        for (int side = 0; side < 4; side++)
            _mate[side] = mate != null ? Neighbor(mate, side) ?? Cloud(side) : Cloud(side);
    }

    /// <summary>The plane of a neighbor. When nobody goes with them, the other seat is empty: there is only one cloud with a hat.</summary>
    public Crew(NPC pilot, NPC? second)
    {
        Mate = second;
        for (int side = 0; side < 4; side++)
        {
            _me[side] = Neighbor(pilot, side) ?? Cloud(side);
            _mate[side] = second != null ? Neighbor(second, side) : null;
        }
    }

    /// <summary>Whether everybody has their picture.</summary>
    public bool Ready => Array.TrueForAll(_me, static each => each != null);

    /// <summary>The game draws the farmer once for each side while the curtain is closed: one in each frame.</summary>
    public void Sketch(SpriteBatch b)
    {
        for (int side = 0; side < 4 && _farmer != null; side++)
        {
            if (_me[side] != null)
                continue;
            (int picture, int facing, bool flip) = Poses[side];
            if (DuoFace.Small(b, _farmer, picture, facing, flip, ModEntry.ModMonitor) is { } small)
                _me[side] = new Bust(Array.ConvertAll(small.Pixels, static c => c.PackedValue), small.Wide, small.Tall - 2);
            else if (++_tries > 8)
                _me[side] = Plain(_farmer, side);
            return;
        }
    }

    private static Bust? Neighbor(NPC who, int side)
    {
        if (who.Sprite is not { Texture: { IsDisposed: false } sheet } sprite)
            return null;
        int wide = Math.Max(16, sprite.SpriteWidth), tall = Math.Max(24, sprite.SpriteHeight), row = side switch { 0 => 2, 1 => 1, 2 => 0, _ => 3 };
        var from = new Rectangle(0, row * tall, wide, tall);
        Dots.Sheet dots = Dots.Of(sheet);
        if (!dots.Has(from))
            from.Y = 0;
        return dots.Has(from) ? new Bust(Dots.Cut(dots, from), wide, Math.Max(1, tall - 8)) : null;
    }

    // ------------------------------------------------------------------ painted by hand
    /// <summary>The farmer in five colors, for where the game cannot be asked for their picture.</summary>
    private static Bust Plain(Farmer who, int side)
    {
        const int wide = 16, rows = 24;
        var art = new uint[wide * rows];
        Color hair = who.hairstyleColor.Value, shirt = new(70, 110, 190), skin = new(248, 204, 160);
        void Disc(float cx, float cy, float rx, float ry, Color tone)
        {
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < wide; x++)
                {
                    float dx = (x + 0.5f - cx) / rx, dy = (y + 0.5f - cy) / ry, d = dx * dx + dy * dy;
                    if (d <= 1f)
                        art[y * wide + x] = Ink.Shade(tone.PackedValue, d > 0.72f ? 190 : dx + dy < -0.4f ? 256 : 232);
                }
            }
        }
        Disc(8f, 22f, 5.4f, 6f, shirt);
        Disc(8f, 11f, 5.6f, 6f, side == 0 ? hair : skin);
        Disc(8f, 8.4f, 6.2f, 5f, hair);
        if (side == 2)
        {
            art[12 * wide + 6] = art[12 * wide + 9] = Dyes.Of(Dyes.Dark, 0);
        }
        return new Bust(art, wide, rows);
    }

    /// <summary>The cloud with the hat from its four sides, one beside the other, with its dark outline.</summary>
    internal static (uint[] Art, int Wide, int Tall) CloudSheet()
    {
        Bust first = Cloud(0);
        int wide = first.Wide + 2, tall = first.Rows + 2;
        var sheet = new uint[wide * 4 * tall];
        for (int side = 0; side < 4; side++)
        {
            Bust one = Cloud(side);
            uint At(int x, int y) => (uint)x < one.Wide && (uint)y < one.Rows ? one.Art[y * one.Wide + x] : 0;
            for (int y = 0; y < tall; y++)
            {
                for (int x = 0; x < wide; x++)
                {
                    uint here = At(x - 1, y - 1);
                    if (here == 0 && (At(x - 2, y - 1) | At(x, y - 1) | At(x - 1, y - 2) | At(x - 1, y)) != 0)
                        here = Dyes.Of(y < 12 ? Dyes.Wood : Dyes.Blue, 0);
                    sheet[y * wide * 4 + side * wide + x] = here;
                }
            }
        }
        return (sheet, wide * 4, tall);
    }

    /// <summary>The cloud with the straw hat, from any side.</summary>
    private static Bust Cloud(int side)
    {
        const int wide = 22, rows = 25;
        var art = new uint[wide * rows];
        void Puff(float cx, float cy, float r)
        {
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < wide; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    if (dx * dx + dy * dy <= r * r)
                        art[y * wide + x] = Dyes.Of(Dyes.Cloud, dy > r * 0.55f ? 2 : dy > r * 0.2f || dx > r * 0.6f ? 3 : dx + dy < -r * 0.5f ? 5 : 4);
                }
            }
        }
        Puff(5f, 19.5f, 4.6f);
        Puff(17f, 19.5f, 4.6f);
        Puff(11f, 21f, 5.4f);
        Puff(11f, 16f, 7.2f);
        // the hat: its brim, its crown and a red ribbon
        for (int y = 2; y < 12; y++)
        {
            for (int x = 1; x < wide - 1; x++)
            {
                float dx = x + 0.5f - 11f, brim = dx / 9f, up = (y + 0.5f - 10f) / 1.7f, crown = dx / 5f, top = (y + 0.5f - 9f) / 6.2f;
                if (y < 10 && crown * crown + top * top <= 1f)
                    art[y * wide + x] = y is 7 or 8 ? Dyes.Of(Dyes.Red, dx < -1f ? 4 : 3) : Dyes.Of(Dyes.Gold, (x + y) % 3 == 0 ? 3 : dx < 0f ? 5 : 4);
                else if (brim * brim + up * up <= 1f)
                    art[y * wide + x] = Dyes.Of(Dyes.Gold, up > 0.2f ? 2 : (x + y) % 3 == 0 ? 3 : 4);
            }
        }
        if (side == 0)
            return new Bust(art, wide, rows);
        int shift = side == 1 ? 3 : side == 3 ? -3 : 0;
        uint dark = Dyes.Of(Dyes.Dark, 0), blush = Dyes.Of(Dyes.Pink, 4);
        for (int k = -1; k <= 1; k += 2)
        {
            if (side != 2 && k == -Math.Sign(shift))
                continue;
            int x = 10 + shift + (k > 0 ? 4 : -3);
            art[14 * wide + x] = art[15 * wide + x] = dark;
            art[17 * wide + x + k] = art[17 * wide + x + k * 2] = blush;
        }
        for (int x = 10 + shift; x <= 12 + shift; x++)
            art[(x == 11 + shift ? 18 : 17) * wide + x] = dark;
        return new Bust(art, wide, rows);
    }

    // ------------------------------------------------------------------ in the plane
    /// <summary>Which side of somebody is seen, from where they look and from where they are looked at.</summary>
    private static int SideOf(float heading, float eye)
    {
        float off = MathHelper.WrapAngle(heading - eye);
        return MathF.Abs(off) < 0.85f ? 0 : MathF.Abs(off) > 2.3f ? 2 : off > 0f ? 1 : 3;
    }

    /// <param name="chats">Whoever goes along is saying something, and turns towards the farmer.</param>
    /// <param name="around">The light of the lamps of the place where they are.</param>
    public void Sit(VoxelModel model, in Pose pose, in Lens lens, List<Dot> dots, bool chats, byte around = Dot.Dim)
    {
        int side = SideOf(pose.Heading, lens.Heading);
        float roll = MathF.Cos(MathHelper.WrapAngle(pose.Heading - lens.Heading)) * pose.Roll + lens.Roll;
        Put(_me[side], model.Seat, pose, lens, dots, roll, around);
        Put(_mate[chats ? SideOf(pose.Heading - MathHelper.PiOver2, lens.Heading) : side], model.Second, pose, lens, dots, roll, around);
    }

    /// <summary>The same in a small drawing, as somebody who is on the ground sees them.</summary>
    public void Sit(Miniature page, VoxelModel model, in Pose pose)
    {
        (Vector3 side, Vector3 up, Vector3 ahead) = pose.Axes;
        int seen = SideOf(pose.Heading, 0f);
        foreach ((Bust? bust, Vector3 seat) in new[] { (_me[seen], model.Seat), (_mate[seen], model.Second) })
        {
            if (bust is not { } who)
                continue;
            Vector3 at = side * seat.X + up * (seat.Y + (who.Rows > 30 ? 3f : 0f)) + ahead * seat.Z;
            page.Plant(who.Art, who.Wide, who.Rows, new Vector3(at.X, at.Z, -at.Y));
        }
    }

    private static void Put(Bust? bust, Vector3 seat, in Pose pose, in Lens lens, List<Dot> dots, float roll, byte around)
    {
        if (bust is { } who)
            Swarm.Seat(who.Art, who.Wide, who.Rows, pose.On(seat + new Vector3(0f, who.Rows > 30 ? 3f : 0f, 0f)), roll, lens, dots, around: around);
    }
}
