using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>The pictures of what is on the floor, on the stove or in the hands while something goes wrong at home.</summary>
internal static class MishapArt
{
    internal readonly record struct Piece(int X, int Y, int Width, int Height, int Frames)
    {
        internal Rectangle Frame(int which) => new(X + (which % Frames + Frames) % Frames * (Width + 1), Y, Width, Height);
        internal Vector2 Foot => new(Width / 2f, Height);
    }

    internal static Texture2D Sheet => WardrobeModule.Art("assets/home/mishaps.png");

    // written by 04_Scripts_y_Docs/sucesos_de_la_casa/pinta_sucesos.py --lista
    internal static readonly Dictionary<string, Piece> Pieces = new()
    {
        ["pan"] = new(0, 0, 22, 13, 1),
        ["pan_burnt"] = new(23, 0, 22, 13, 1),
        ["lid"] = new(46, 0, 18, 11, 1),
        ["bowl"] = new(65, 0, 20, 14, 2),
        ["cream"] = new(107, 0, 10, 10, 1),
        ["band_duck"] = new(118, 0, 13, 12, 1),
        ["band_heart"] = new(132, 0, 13, 12, 1),
        ["band_big"] = new(146, 0, 20, 18, 1),
        ["on_duck"] = new(167, 0, 6, 4, 1),
        ["on_heart"] = new(174, 0, 6, 4, 1),
        ["on_big"] = new(181, 0, 10, 8, 1),
        ["ouch"] = new(192, 0, 7, 7, 2),
        ["kettle"] = new(208, 0, 20, 16, 1),
        ["tray"] = new(0, 19, 24, 11, 4),
        ["soup"] = new(100, 19, 24, 17, 1),
        ["flour"] = new(125, 19, 16, 18, 1),
        ["jar"] = new(142, 19, 14, 15, 1),
        ["jar_lid"] = new(157, 19, 14, 5, 1),
        ["beetle"] = new(172, 19, 17, 11, 4),
        ["mouse"] = new(0, 38, 20, 10, 4),
        ["frog"] = new(84, 38, 16, 10, 3),
        ["glass"] = new(135, 38, 18, 18, 1),
        ["pot"] = new(154, 38, 22, 14, 4),
        ["drop"] = new(246, 38, 3, 5, 1),
        ["puddle1"] = new(0, 57, 14, 6, 1),
        ["puddle2"] = new(15, 57, 24, 10, 1),
        ["puddle3"] = new(40, 57, 34, 14, 1),
        ["foam1"] = new(75, 57, 16, 10, 1),
        ["foam2"] = new(92, 57, 28, 17, 1),
        ["foam3"] = new(121, 57, 42, 25, 1),
        ["beard"] = new(164, 57, 10, 6, 1),
        ["foam_hat"] = new(175, 57, 14, 8, 1),
        ["bubble"] = new(0, 83, 22, 22, 3),
        ["pop"] = new(69, 83, 22, 22, 3),
        ["keys"] = new(138, 83, 13, 10, 1),
        ["sock"] = new(152, 83, 9, 11, 1),
        ["cookie"] = new(162, 83, 9, 8, 1),
        ["dust"] = new(172, 83, 16, 13, 3),
        ["coins"] = new(223, 83, 14, 9, 1),
        ["antenna"] = new(0, 106, 22, 18, 1),
        ["arrow"] = new(23, 106, 9, 8, 1),
        ["clover3"] = new(33, 106, 11, 11, 1),
        ["clover4"] = new(45, 106, 11, 12, 1),
        ["crown"] = new(57, 106, 21, 10, 1),
        ["umbrella"] = new(79, 106, 48, 27, 1),
        ["stick"] = new(128, 106, 7, 17, 1),
        ["camera"] = new(136, 106, 15, 21, 2),
        ["photo"] = new(0, 134, 58, 66, 3),
        ["gull"] = new(177, 134, 24, 24, 1)
    };
}
