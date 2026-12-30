using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// The cloud with the straw hat, that goes along with whoever has nobody to go with. It has its portraits in a sheet like those
/// of the neighbors, with the same faces in the same order.
/// </summary>
internal static class HatCloud
{
    private const int Side = 64, Faces = 10;

    /// <summary>The faces that only she has, after those that every neighbor has.</summary>
    internal const int Surprised = 6, Calm = 7, Wink = 8, Thinking = 9;
    private static Texture2D? _sheet;

    private static readonly uint[] Puff = { Of(74, 104, 164), Of(128, 164, 212), Of(172, 202, 234), Of(212, 230, 248), Of(238, 247, 254), Of(255, 255, 255) };
    private static readonly uint[] Straw = { Of(92, 44, 20), Of(166, 100, 30), Of(208, 144, 42), Of(238, 184, 66), Of(252, 218, 112), Of(255, 242, 178) };
    private static readonly uint[] Band = { Of(110, 24, 38), Of(172, 40, 50), Of(222, 74, 66), Of(246, 128, 96) };
    private static readonly uint Eye = Of(44, 34, 72), Blush = Of(252, 172, 186), Mouth = Of(150, 50, 70), Tongue = Of(240, 124, 130), Tear = Of(110, 190, 246);

    private static uint Of(int r, int g, int b) => 0xff000000u | (uint)b << 16 | (uint)g << 8 | (uint)r;

    /// <summary>Its portraits: two in each row, as in the game.</summary>
    internal static Texture2D Portrait
    {
        get
        {
            if (_sheet is { IsDisposed: false })
                return _sheet;
            var all = new uint[Side * 2 * Side * (Faces / 2)];
            for (int face = 0; face < Faces; face++)
            {
                uint[] one = Paint(face);
                for (int y = 0; y < Side; y++)
                    Array.Copy(one, y * Side, all, (face / 2 * Side + y) * Side * 2 + face % 2 * Side, Side);
            }
            _sheet = new Texture2D(Game1.graphics.GraphicsDevice, Side * 2, Side * (Faces / 2));
            _sheet.SetData(all);
            return _sheet;
        }
    }

    internal static void Forget()
    {
        _sheet?.Dispose();
        _sheet = null;
    }

    /// <summary>One face, in dots of 64 by 64.</summary>
    internal static uint[] Paint(int face)
    {
        var art = new uint[Side * Side];
        (float X, float Y, float R)[] balls = { (16f, 50f, 10.5f), (48f, 50f, 10.5f), (22f, 37f, 10f), (43f, 37f, 10f), (32f, 44f, 17f) };
        for (int y = 0; y < Side - 1; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                float best = -1f, u = 0f, v = 0f;
                foreach ((float cx, float cy, float r) in balls)
                {
                    float dx = (x + 0.5f - cx) / r, dy = (y + 0.5f - cy) / r, inside = 1f - dx * dx - dy * dy;
                    if (inside > best)
                        (best, u, v) = (inside, dx, dy);
                }
                if (best < 0f)
                    continue;
                float light = -u * 0.5f - v * 0.8f;
                int tone = best < 0.1f && light < 0.1f ? 2 : light > 0.42f ? 5 : light > -0.12f ? 4 : light > -0.56f ? 3 : 2;
                art[y * Side + x] = Puff[tone];
            }
        }
        Face(art, face);
        Hat(art);
        Edge(art);
        return art;
    }

    private static void Box(uint[] art, int x, int y, int wide, int tall, uint tone)
    {
        for (int j = Math.Max(0, y); j < Math.Min(Side, y + tall); j++)
        {
            for (int i = Math.Max(0, x); i < Math.Min(Side, x + wide); i++)
                art[j * Side + i] = tone;
        }
    }

    private static void Rows(uint[] art, int x, int y, uint tone, params string[] rows)
    {
        for (int j = 0; j < rows.Length; j++)
        {
            for (int i = 0; i < rows[j].Length; i++)
            {
                if (rows[j][i] != '.')
                    art[(y + j) * Side + x + i] = rows[j][i] switch { 'w' => Puff[5], 'm' => Mouth, 't' => Tongue, 'd' => Tear, 'g' => Of(136, 206, 240), 'G' => Of(206, 240, 252), 'l' => Straw[1], _ => tone };
            }
        }
    }

    private static void Face(uint[] art, int face)
    {
        for (int side = 0; side < 2; side++)
        {
            int x = side == 0 ? 22 : 38;
            switch (face)
            {
                case CloudIcons.Happy:
                    Rows(art, x - 1, 42, Eye, "..##..", ".####.", "##..##", "#....#");
                    break;
                case CloudIcons.Love:
                    Rows(art, x - 1, 41, Of(236, 74, 110), "##.##.", "#w####", "######", ".####.", "..##..");
                    break;
                case CloudIcons.Special:
                    // the goggles of whoever flies
                    Rows(art, x - 3, 40, Eye, "..lllll..", ".lGGgggl.", "lGGgggggl", "lGgg##ggl", "lggg##ggl", "lggg##ggl", ".lgggggl.", "..lllll..");
                    if (side == 0)
                        Box(art, 28, 43, 7, 2, Straw[1]);
                    break;
                case Surprised:
                    Rows(art, x - 1, 40, Eye, ".####.", "#ww###", "#ww###", "######", "######", ".####.");
                    Rows(art, x - 1, 36, Eye, side == 0 ? "..###" : "###..");
                    break;
                case Calm:
                    Rows(art, x - 1, 43, Eye, "#....#", "##..##", ".####.");
                    break;
                case Wink when side == 1:
                    Rows(art, x - 1, 43, Eye, ".#####", "##....");
                    break;
                case Thinking:
                    Rows(art, x, 41, Eye, ".##.", "#ww#", "#ww#", "####", "####", ".##.");
                    Rows(art, x - 1, side == 0 ? 38 : 36, Eye, side == 0 ? ".####" : "####.");
                    break;
                default:
                    Rows(art, x, 41, Eye, ".##.", "#w##", "####", "####", "####", ".##.");
                    if (face == CloudIcons.Sad)
                        Rows(art, x - 1, 38, Eye, side == 0 ? "...##" : "##...", side == 0 ? ".##.." : "..##.");
                    break;
            }
            if (face != CloudIcons.Special)
                Box(art, side == 0 ? 17 : 42, 49, 5, 2, Blush);
        }
        switch (face)
        {
            case CloudIcons.Happy or CloudIcons.Special or CloudIcons.Love:
                Rows(art, 28, 50, Eye, "########", "#mmmmmm#", ".#mttm#.", "..####..");
                break;
            case Surprised:
                Rows(art, 29, 50, Eye, ".####.", "#mmmm#", "#mttm#", ".####.");
                break;
            case Wink:
                Rows(art, 28, 50, Eye, "#......#", ".######.", "..#tt#..", "...##...");
                break;
            case Thinking:
                Rows(art, 31, 52, Eye, "######");
                break;
            case CloudIcons.Sad:
                Rows(art, 29, 52, Eye, ".####.", "#....#");
                Rows(art, 18, 47, Tear, ".d.", "ddd", "dwd", ".d.");
                break;
            default:
                Rows(art, 28, 50, Eye, "#......#", ".#....#.", "..####..");
                break;
        }
    }

    private static void Hat(uint[] art)
    {
        for (int y = 2; y < 38; y++)
        {
            for (int x = 1; x < Side - 1; x++)
            {
                float dx = x + 0.5f - 32f, crown = dx / 14f, top = (y + 0.5f - 25f) / 19f, bend = 27.5f - dx * dx * 0.006f, brim = dx / 27f, flat = (y + 0.5f - bend) / 5.6f;
                bool weave = (x + y / 2 * 3) % 5 == 0;
                if (y < bend - 0.5f && crown * crown + top * top <= 1f)
                {
                    float round = -crown * 0.6f - top * 0.5f;
                    art[y * Side + x] = y >= bend - 8f + crown * crown * 1.5f ? Band[round > 0.42f ? 3 : round > -0.12f ? 2 : 1] : Straw[Math.Clamp((round > 0.62f ? 5 : round > 0.2f ? 4 : round > -0.2f ? 3 : 2) - (weave ? 1 : 0), 1, 5)];
                }
                else if (brim * brim + flat * flat <= 1f)
                {
                    art[y * Side + x] = Straw[flat > 0.55f ? 1 : (flat > 0.1f ? 3 : 4) - (weave ? 1 : 0) + (dx < -8f && flat < 0f ? 1 : 0)];
                }
            }
        }
        // and a small flower in the ribbon
        Rows(art, 40, 17, Puff[5], ".##.", "####", ".##.");
        Box(art, 41, 18, 2, 1, Straw[3]);
    }

    /// <summary>A dark line all around, in the color of what it surrounds.</summary>
    private static void Edge(uint[] art)
    {
        var from = (uint[])art.Clone();
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                if (from[y * Side + x] != 0)
                    continue;
                uint near = 0;
                if (x > 0 && from[y * Side + x - 1] is var a and not 0)
                    near = a;
                if (x < Side - 1 && from[y * Side + x + 1] is var c and not 0)
                    near = c;
                if (y > 0 && from[(y - 1) * Side + x] is var d and not 0)
                    near = d;
                if (y < Side - 1 && from[(y + 1) * Side + x] is var e and not 0)
                    near = e;
                if (near != 0)
                    art[y * Side + x] = (near >> 16 & 0xff) > (near & 0xff) || (near >> 16 & 0xff) > 200 ? Puff[0] : Straw[0];
            }
        }
    }
}
