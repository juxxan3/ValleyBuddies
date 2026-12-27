using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Clouds;
using static ValleyBuddies.Systems.Air.Engine.Dyes;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>The clouds that wait on the road of a race, and what comes out of them.</summary>
internal static class Toys
{
    private static readonly string[] Ask = { ".###.", "#...#", "....#", "..##.", "..#..", ".....", "..#.." };

    /// <summary>A cloud in a bad mood, dot by dot.</summary>
    private static readonly string[] Gloom =
    {
        "........####..........", "......##3333##........", ".....#33333333#.###...", "....#3333333333#333#..", "...#3333333333333333#.", "..#332333333333333323#",
        ".#33d233333333332d333#", ".#333dd33333333dd3333#", ".#23333dd3333dd333322#", ".#2233333333333333222#", ".#1222233dddd33222221#", "..#11222d2222d222211#.",
        "...##1112222222111##..", ".....############.....", "....b....b....b....b..", "...bw...bw...bw...bw..", "...bb...bb...bb...bb.."
    };

    /// <summary>And one that is on duty, with its sign on.</summary>
    private static readonly string[] Cab =
    {
        ".........####.........", "........#yyyy#........", "........#yyyy#........", ".......########.......", ".....##55555555##.....", "....#555555555555###..",
        "..###5555555555555555#", ".#5555555555555555555#", ".#5555555d5555d555555#", ".#5555555d5555d555554#", ".#4555pp555555555pp54#", ".#4455555d5555d555544#",
        ".#4444555dddd5555444#.", "..#kykykykykykykykyk#.", "..#ykykykykykykykyky#.", "...##333333333333##...", ".....############....."
    };

    private static VoxelModel? _box, _puddle, _rain;
    private static readonly VoxelModel?[] Hens = new VoxelModel?[2];
    private static readonly Dictionary<Gift, Texture2D> Portraits = new();

    /// <summary>A small cloud with a question on each of its sides.</summary>
    public static VoxelModel Box => _box ??= CarveBox();

    /// <summary>A puddle of slime, that is quite pleased to be there.</summary>
    public static VoxelModel Puddle => _puddle ??= CarvePuddle();

    /// <summary>A cloud that got out of bed on the wrong side.</summary>
    public static VoxelModel Rain => _rain ??= CarveRain();

    /// <summary>A hen in a hurry: first one foot, then the other.</summary>
    public static VoxelModel Hen(int step) => Hens[step & 1] ??= CarveHen(step & 1);

    /// <summary>What is seen in the small cloud of whoever has got something.</summary>
    public static (Texture2D Texture, Rectangle Source) PictureOf(Gift gift)
    {
        if (gift == Gift.Gust && CloudIcons.TryPicture("own:wind", out Texture2D wind, out Rectangle source))
            return (wind, source);
        if (Portraits.TryGetValue(gift, out Texture2D? known) && !known.IsDisposed)
            return (known, known.Bounds);
        const int wide = 22, tall = 20;
        var page = new Miniature(wide, tall, new Point(wide / 2, 13));
        page.Clear();
        switch (gift)
        {
            case Gift.Slime:
                page.Add(Puddle, 0f, new Vector3(0f, 1f, 0f), scale: 0.8f);
                break;
            case Gift.Hen:
                page.Add(Hen(0), 2.3f, new Vector3(0f, -2f, 0f), scale: 0.95f);
                break;
            case Gift.Bubble:
                Soap(page.Page, wide, tall);
                break;
            case Gift.Taxi:
                Copy(Cab, page.Page, wide);
                break;
            default:
                Copy(Gloom, page.Page, wide);
                break;
        }
        if (gift is Gift.Slime or Gift.Hen)
            page.Outline();
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        texture.SetData(page.Page);
        Portraits[gift] = texture;
        return (texture, texture.Bounds);
    }

    private static void Copy(string[] drawing, uint[] page, int wide)
    {
        for (int y = 0; y < drawing.Length; y++)
        {
            for (int x = 0; x < drawing[y].Length; x++)
            {
                uint tone = drawing[y][x] switch
                {
                    '#' or 'd' => Ink.Of(38, 18, 30),
                    '1' => Ink.Of(98, 102, 122),
                    '2' => Ink.Of(136, 142, 160),
                    '3' => Ink.Of(172, 180, 196),
                    '4' => Ink.Of(214, 226, 246),
                    '5' => 0xffffffffu,
                    'b' => Ink.Of(92, 150, 226),
                    'w' => Ink.Of(214, 236, 255),
                    'y' => Ink.Of(250, 204, 72),
                    'k' => Ink.Of(52, 44, 62),
                    'p' => Ink.Of(250, 176, 190),
                    _ => 0u
                };
                if (tone != 0u)
                    page[(y + 1) * wide + x] = tone;
            }
        }
    }

    /// <summary>A soap bubble: a round edge, the light of the sky at one side and what comes through at the other.</summary>
    private static void Soap(uint[] page, int wide, int tall)
    {
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                float dx = x + 0.5f - wide / 2f, dy = y + 0.5f - tall / 2f, far = MathF.Sqrt(dx * dx + dy * dy), lit = (dx * -0.7f + dy * -0.7f) / 8.5f;
                if (far > 9.4f)
                    continue;
                uint tone = far > 8.2f ? Ink.Of(92, 126, 200) : far > 7f ? lit > 0.3f ? Ink.Of(250, 214, 240) : lit < -0.3f ? Ink.Of(178, 236, 240) : Ink.Of(170, 206, 250) : Ink.Of(208, 234, 255);
                if (far is > 4.6f and < 6.4f && lit > 0.42f || far is > 5.2f and < 6.4f && lit < -0.58f)
                    tone = 0xffffffffu;
                page[y * wide + x] = tone;
            }
        }
    }

    public static void Forget()
    {
        foreach (Texture2D each in Portraits.Values)
            each.Dispose();
        Portraits.Clear();
    }

    private static VoxelModel CarveBox()
    {
        var c = new Carver(40, 40, 40, 6);
        (int, int) Paint(int x, int y, int z)
        {
            // each side is read by whoever stands before it
            int across = Math.Abs(z) >= Math.Abs(x) ? z < 0 ? x : -x : x < 0 ? -z : z, row = 11 - y;
            if (row >= 0 && row < Ask.Length && across is >= -2 and <= 2 && Ask[row][across + 2] == '#' && Math.Max(Math.Abs(x), Math.Abs(z)) >= 4)
                return (Violet, 2);
            return (Cloud, y < 3 ? 3 : y < 6 ? 4 : 5);
        }
        c.Ball(0f, 8f, 0f, 7.6f, 6.8f, 7.6f, Paint);
        foreach ((float x, float z) in new[] { (-5.4f, -5.4f), (5.4f, -5.4f), (-5.4f, 5.4f), (5.4f, 5.4f) })
            c.Ball(x, 4.6f, z, 3.4f, 3f, 3.4f, Paint);
        return new VoxelModel { Body = c.Finish() };
    }

    private static VoxelModel CarveHen(int step)
    {
        var c = new Carver(40, 40, 40, 6);
        c.Ball(0f, 6.5f, -0.5f, 3.6f, 3.4f, 4.6f, static (_, y, _) => (White, y > 6 ? 5 : 4));
        c.Ball(0f, 9.6f, -4.8f, 1.7f, 2.7f, 1.7f, static (_, _, _) => (White, 5));
        c.Ball(0f, 11f, 3.6f, 2.1f, 2.6f, 2.1f, static (_, _, _) => (White, 5));
        c.Box(0, 13, 2, 0, 15, 4, Red, 4);
        c.Box(0, 10, 6, 0, 10, 7, Orange, 4);
        c.Box(0, 8, 5, 0, 9, 6, Red, 3);
        foreach (int side in new[] { -1, 1 })
        {
            c.Put(side * 2, 11, 4, Dark, 0);
            c.Ball(side * 3.6f, 7f, -1f, 1f, 2f, 3f, static (_, _, _) => (Cream, 4));
            int far = side * (step == 0 ? 3 : -3);
            c.Rod(new Vector3(side * 1.6f, 3f, 0f), new Vector3(side * 1.6f, 0f, far), Orange, 3);
        }
        return new VoxelModel { Body = c.Finish() };
    }

    private static VoxelModel CarvePuddle()
    {
        var c = new Carver(48, 20, 48, 6);
        static (int, int) Paint(int x, int y, int z) => (Green, y >= 2 ? 5 : y >= 1 ? 4 : 3);
        c.Ball(0f, 0f, 0f, 9.5f, 2.6f, 8f, Paint);
        c.Ball(6f, 0f, 5f, 5f, 1.7f, 4f, Paint);
        c.Ball(-7f, 0f, -4f, 4.6f, 1.6f, 3.8f, Paint);
        foreach (int side in new[] { -1, 1 })
            c.Box(side * 3 - 1, 2, -3, side * 3, 3, -3, Dark, 0);
        return new VoxelModel { Body = c.Finish() };
    }

    private static VoxelModel CarveRain()
    {
        var c = new Carver(60, 40, 48, 14);
        static (int, int) Paint(int x, int y, int z) => (Cool, y < -2 ? 1 : y < 2 ? 2 : 3);
        c.Ball(0f, 1f, 0f, 8.5f, 6f, 6f, Paint);
        c.Ball(-7.5f, -0.5f, 0.5f, 5.5f, 4.4f, 4.8f, Paint);
        c.Ball(8f, -0.5f, 0f, 5f, 4.2f, 4.8f, Paint);
        // the eyebrows of somebody who has not had breakfast
        foreach (int side in new[] { -1, 1 })
        {
            c.Box(side * 3 - (side < 0 ? 1 : 0), 1, -7, side * 3 + (side > 0 ? 1 : 0), 2, -5, Dark, 0);
            c.Put(side * 2, 4, -6, Dark, 0);
            c.Put(side * 3, 4, -6, Dark, 0);
            c.Put(side * 4, 5, -6, Dark, 0);
        }
        return new VoxelModel { Body = c.Finish() };
    }
}
