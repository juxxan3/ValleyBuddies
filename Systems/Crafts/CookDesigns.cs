using System;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// The bank of dish designs: 24 kinds of dish x 6 sets of crockery x 7 garnishes = 1,008 drawings, all put together in code.
/// In a mold, 1/2/3 mark where the main ingredient shows (it takes its colour), P/p/q are the crockery, and the rest are
/// fixed colours. The garnish is a small patch laid over the food; which one depends on the second ingredient.
/// </summary>
public static class CookDesigns
{
    public const int TypeCount = 24;
    public const int PlateCount = 6;
    public const int GarnishCount = 7;
    public const int PerType = PlateCount * GarnishCount;
    public const int Count = TypeCount * PerType;
    public const int Side = 16;

    private const string Palette =
        "o4a2c14 Be8b868 bc89040 da06828 wf8e8c0 Wffffff g58a838 G387828 N2c4838 rd84838 yf0c830 Yf8e070 sb07838 nf0d890 cd8f0f8 C88b8c8";

    /// <summary>Light, middle and dark of each set of crockery.</summary>
    private static readonly Color[][] Plates =
    {
        new[] { new Color(244, 244, 248), new Color(208, 216, 232), new Color(168, 180, 200) }, // porcelain
        new[] { new Color(232, 152, 104), new Color(200, 112, 64), new Color(152, 76, 40) },    // terracotta
        new[] { new Color(136, 184, 240), new Color(88, 136, 208), new Color(56, 96, 160) },    // blue glaze
        new[] { new Color(160, 216, 144), new Color(104, 176, 96), new Color(64, 128, 64) },    // green glaze
        new[] { new Color(224, 176, 112), new Color(184, 136, 72), new Color(136, 92, 40) },    // wood
        new[] { new Color(128, 136, 160), new Color(88, 96, 120), new Color(56, 64, 88) },      // slate
    };

    private static readonly Color[] Iron = { new Color(140, 148, 164), new Color(92, 100, 116), new Color(58, 63, 76) };

    /// <summary>Five by two each. 0 is no garnish.</summary>
    private static readonly (string Colors, string Top, string Bottom)[] Garnishes =
    {
        ("", ".....", "....."),
        ("g58a838 G387828", "..gg.", ".gGg."),                 // sprig of leaves
        ("rd84838 yf0c830", "r..y.", ".y..r"),                 // fruit slices
        ("ff09080 Ff8c0b0", "fF.f.", ".f.fF"),                 // flakes of fish
        ("Wffffff wf0e8d0", ".WW..", "WwWW."),                 // a spoon of cream
        ("me070c0 Mf0a0e0", "m.M..", ".M.m."),                 // petals
        ("hfffff0 H90e8f0", "h...h", "..H.."),                 // sparkles
    };

    private static readonly (int X, int Y, string[] Rows)[] Types =
    {
        // 1 bread, cut open
        (5, 2, new[]
        {
            "................", "................", "....oooooooo....", "...oBBBBBBBBo...", "..oBBbBBBbBBBo..", "..obbbbbbbbbbo..",
            "..o1111111111o..", "..o2121212122o..", "..o3333333333o..", "..obbbbbbbbbbo..", "..oddddddddddo..", "...oooooooooo...",
            ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................", "................",
        }),
        // 2 soup
        (5, 5, new[]
        {
            "................", "................", "................", "................", "..oooooooooooo..", ".oP1111111111Po.",
            ".oP1212121211Po.", ".opP11111111Ppo.", ".opPPPPPPPPPPpo.", "..opPPPPPPPPpo..", "..oppPPPPPPppo..", "...oppppppppo...",
            "....oqqqqqqo....", ".....oooooo.....", "................", "................",
        }),
        // 3 skewer
        (5, 3, new[]
        {
            "................", "................", "................", "................", "................", "..ooo.ooo.ooo...",
            ".o111o222o111o..", "so121o212o121oss", ".o111o222o111o..", "..ooo.ooo.ooo...", "................", ".qppppppppppppq.",
            "..qqqqqqqqqqqq..", "................", "................", "................",
        }),
        // 4 turnover
        (5, 3, new[]
        {
            "................", "................", "................", "................", ".....oooooo.....", "...ooBBBBBBoo...",
            "..oBBBbBBbBBBo..", ".oBB11BBBB11BBo.", ".oBb1221bb1221o.", ".odbbbbbbbbbbdo.", "..odddddddddo...", "...ooooooooo....",
            ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................", "................",
        }),
        // 5 tart
        (5, 5, new[]
        {
            "................", "................", "................", "................", "....oooooooo....", "..oo11111111oo..",
            ".oB1121111211Bo.", ".oB1111211111Bo.", ".oBB11111111BBo.", ".obBBBBBBBBBBbo.", "..obbbbbbbbbbo..", "...oddddddddo...",
            "....oooooooo....", ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................",
        }),
        // 6 stew, in an enamel pot
        (5, 4, new[]
        {
            "................", "................", "................", "....oooooooo....", "...o11111111o...", ".oop12111211poo.",
            ".opp11111111ppo.", ".ooqppppppppqoo.", "..oqpPppppppqo..", "..oqpPppppppqo..", "..oqppppppppqo..", "..oqqppppppqqo..",
            "...oqqqqqqqqo...", "....oooooooo....", "................", "................",
        }),
        // 7 salad
        (5, 2, new[]
        {
            "................", "................", "................", "....g1.gg.1g....", "...g11g11g11g...", "..o1g1121g11go..",
            ".oP11g1111g11Po.", ".opPPPPPPPPPPpo.", ".opPPPPPPPPPPpo.", "..opPPPPPPPPpo..", "..oppPPPPPPppo..", "...oppppppppo...",
            "....oqqqqqqo....", ".....oooooo.....", "................", "................",
        }),
        // 8 pizza
        (5, 6, new[]
        {
            "................", "................", "....oooooooo....", "..ooBBBBBBBBoo..", ".oBB11111111BBo.", ".oB1121111211Bo.",
            "oB111111211111Bo", "oB112111111111Bo", "oB111111112111Bo", ".oB1111211111Bo.", ".oBB11111111BBo.", "..ooBBBBBBBBoo..",
            "....oooooooo....", ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................",
        }),
        // 9 burger
        (5, 0, new[]
        {
            "................", "................", "....oooooooo....", "...oBBwBBwBBo...", "..oBBBBBBBBBBo..", "..obbbbbbbbbbo..",
            ".og1g1g1g1g1ggo.", ".o111111111111o.", ".o222222222222o.", ".oyyyyyyyyyyyyo.", "..obbbbbbbbbbo..", "..oddddddddddo..",
            "...oooooooooo...", ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................",
        }),
        // 10 cake
        (5, 1, new[]
        {
            "................", "................", "................", "...oooooooooo...", "..oWWWWWWWWWWo..", "..oWwWWwWWwWWo..",
            "..o1111111111o..", "..oBBBBBBBBBBo..", "..o2222222222o..", "..oBBBBBBBBBBo..", "..obbbbbbbbbbo..", "...oooooooooo...",
            ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................", "................",
        }),
        // 11 cookie
        (5, 1, new[]
        {
            "................", "................", "................", "....oooooooo....", "...oBBBBBBBBo...", "..oBB1BBBB1BBo..",
            "..oBBBBB1BBBBo..", "..oB1BBBBBB1Bo..", "..obBBB1BBBBbo..", "..obb1bbbb1bbo..", "...obbbbbbbbo...", "....oooooooo....",
            ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................", "................",
        }),
        // 12 juice
        (2, 1, new[]
        {
            "................", ".........pp.....", "........pP......", "...ooooopPooo...", "...oc111p111o...", "...oc1111111o...",
            "...oc1121111o...", "...oc1111211o...", "....oc11111o....", "....oc12111o....", "....oc11111o....", "....oC22222o....",
            ".....ooooooo....", ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................",
        }),
        // 13 ice cream
        (5, 0, new[]
        {
            "................", "................", ".....oooooo.....", "....o111111o....", "...o11211111o...", "...o11111211o...",
            "..oo12111111oo..", "..oPPPPPPPPPPo..", "..opPPPPPPPPpo..", "...opPPPPPPpo...", "....oppppppo....", ".....oqppqo.....",
            ".....oqppqo.....", "....oqqppqqo....", "....oooooooo....", "................",
        }),
        // 14 rolls
        (5, 2, new[]
        {
            "................", "................", "................", "................", "..oooooo.oooooo.", ".oNNNNNNoNNNNNNo",
            ".oNWWWWNoNWWWWNo", ".oNW11WNoNW11WNo", ".oNW12WNoNW21WNo", ".oNWWWWNoNWWWWNo", ".oNNNNNNoNNNNNNo", "..oooooo.oooooo.",
            "qppppppppppppppq", ".qqqqqqqqqqqqqq.", "................", "................",
        }),
        // 15 pasta
        (5, 2, new[]
        {
            "................", "................", "................", "................", "......1111......", "....n11211n.....",
            "...nn111111nn...", "..onnnn11nnnno..", ".oPnnnnnnnnnnPo.", "oPPPnnnnnnnnPPPo", "opPPPPPPPPPPPPpo", ".oppPPPPPPPPppo.",
            "..ooppppppppoo..", "....oooooooo....", "................", "................",
        }),
        // 16 rice bowl
        (5, 1, new[]
        {
            "................", "................", "................", ".....111111.....", "...WW121121WW...", "..oWWW1111WWWo..",
            ".oPWWWWWWWWWWPo.", ".opPPPPPPPPPPpo.", ".opPPPPPPPPPPpo.", "..opPPPPPPPPpo..", "..oppPPPPPPppo..", "...oppppppppo...",
            "....oqqqqqqo....", ".....oooooo.....", "................", "................",
        }),
        // 17 pie
        (5, 2, new[]
        {
            "................", "................", "................", "................", "...oooooooooo...", "..oB1B1B1B1BBo..",
            ".oBB1B1B1B1BBBo.", ".oB1B1B1B1B1BBo.", ".oBBBBBBBBBBBBo.", "oPbbbbbbbbbbbbPo", ".opPPPPPPPPPPpo.", "..oppppppppppo..",
            "...oooooooooo...", "................", "................", "................",
        }),
        // 18 omelette
        (6, 3, new[]
        {
            "................", "................", "................", "................", "................", "....oooooooo....",
            "..ooyyyyyyyyoo..", ".oyyyYyyyyYyyyo.", ".oyyyyyyyyyyyyo.", ".o1121yyyyyyyo..", "..o111211yyoo...", "...ooooooooo....",
            "qppppppppppppppq", ".qqqqqqqqqqqqqq.", "................", "................",
        }),
        // 19 dumplings in a steamer
        (5, 2, new[]
        {
            "................", "................", "................", "................", "..ooo.ooo.ooo...", ".oWWWoWWWoWWWo..",
            ".oW1WoW1WoW1Wo..", ".owwwowwwowwwo..", "oPPPPPPPPPPPPPPo", "opqpqpqpqpqpqpqo", "oPPPPPPPPPPPPPPo", "opqpqpqpqpqpqpqo",
            ".oooooooooooooo.", "................", "................", "................",
        }),
        // 20 taco
        (5, 2, new[]
        {
            "................", "................", "................", "................", "....g1g1g1g1....", "...1g111r11g1...",
            "..oyyyyyyyyyyo..", ".oyyYyyyyyyYyyo.", ".oyyyyyyyyyyyyo.", ".oyyyyyyyyyyyyo.", "..oyyyyyyyyyyo..", "...oyyyyyyyyo...",
            "....oooooooo....", ".qppppppppppppq.", "..qqqqqqqqqqqq..", "................",
        }),
        // 21 curry
        (3, 3, new[]
        {
            "................", "................", "................", "................", "................", "....oooooooo....",
            "..ooWWWW1111oo..", ".oPWWWWW11211Po.", "oPPWWWWW11111PPo", "opPPWWWW1121PPpo", ".oppPPPPPPPPppo.", "..ooppppppppoo..",
            "....oooooooo....", "................", "................", "................",
        }),
        // 22 pudding
        (5, 2, new[]
        {
            "................", "................", "................", "................", ".....oooooo.....", "....o222222o....",
            "....o111111o....", "...o11111111o...", "...o11211111o...", "..o1111111111o..", "..o1111112111o..", ".oPP33333333PPo.",
            "opPPPPPPPPPPPPpo", ".oppppppppppppo.", "..oooooooooooo..", "................",
        }),
        // 23 jam
        (5, 1, new[]
        {
            "................", "................", "................", "....oooooooo....", "....oPPPPPPo....", "....oqqqqqqo....",
            "...oc111111co...", "..oc11111111co..", "..oc1WWWWWW1co..", "..oc1WwwwwW1co..", "..oc1WWWWWW1co..", "..oc11111111co..",
            "..oC22222222Co..", "...oooooooooo...", "................", "................",
        }),
        // 24 candy
        (5, 3, new[]
        {
            "................", "................", "................", "................", "................", ".o....oooo....o.",
            "opo.oo1111oo.opo", "opPoo112111ooPpo", "opPPo111111oPPpo", "opPoo111211ooPpo", "opo.oo1111oo.opo", ".o....oooo....o.",
            "................", "................", "................", "................",
        }),
    };

    /// <summary>The number of a design: kind of dish (1..24), crockery (0..5), garnish (0..6).</summary>
    public static int Number(int type, int plate, int garnish)
        => (Math.Clamp(type, 1, TypeCount) - 1) * PerType + Math.Clamp(plate, 0, PlateCount - 1) * GarnishCount + Math.Clamp(garnish, 0, GarnishCount - 1);

    /// <summary>Draws one design: the dish itself, and in white the part that takes the colour of the ingredient.</summary>
    public static void Build(int number, Color[] dish, Color[] filling)
        => Build(number / PerType, Plates[number % PerType / GarnishCount], number % GarnishCount, dish, filling);

    /// <summary>The iron pot of the kitchen table (the stew, without plate colours).</summary>
    public static void BuildPot(Color[] dish, Color[] filling) => Build(5, Iron, 0, dish, filling);

    private static void Build(int type, Color[] plate, int garnish, Color[] dish, Color[] filling)
    {
        Array.Clear(dish, 0, dish.Length);
        Array.Clear(filling, 0, filling.Length);
        (int anchorX, int anchorY, string[] rows) = Types[type];
        Color[] fixedColors = CraftArt.FromRows(Side, Side, Palette, rows);
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                int at = y * Side + x;
                switch (rows[y][x])
                {
                    case '1': dish[at] = new Color(200, 160, 112); filling[at] = Color.White; break;
                    case '2': dish[at] = new Color(184, 144, 100); filling[at] = new Color(206, 206, 206); break;
                    case '3': dish[at] = new Color(160, 124, 84); filling[at] = new Color(160, 160, 160); break;
                    case 'P': dish[at] = plate[0]; break;
                    case 'p': dish[at] = plate[1]; break;
                    case 'q': dish[at] = plate[2]; break;
                    default: dish[at] = fixedColors[at]; break;
                }
            }
        }

        if (garnish <= 0)
            return;
        (string colors, string top, string bottom) = Garnishes[garnish];
        Color[] patch = CraftArt.FromRows(5, 2, colors, top, bottom);
        for (int i = 0; i < patch.Length; i++)
        {
            if (patch[i].A == 0)
                continue;
            int at = (anchorY + i / 5) * Side + anchorX + i % 5;
            dish[at] = patch[i];
            filling[at] = default;
        }
    }

    /// <summary>A black lump with a wisp of smoke.</summary>
    public static readonly Color[] Burnt = CraftArt.FromRows(16, 16, "o181410 k2c2824 K443c34 e7a3018 sb0b0b0 Sd8d8d8",
        "................",
        "......S.........",
        ".......s..S.....",
        "......s....s....",
        ".....S....s.....",
        "......s.........",
        "....oooooooo....",
        "..ookkKkkkkkoo..",
        ".okkKkkkekkkkko.",
        ".okkkkkkkkkKkko.",
        "okkekkKkkkkkkkko",
        "okkkkkkkkkekkkko",
        ".okKkkkkkkkkkko.",
        "..ookkkkkkkkoo..",
        "....oooooooo....",
        "................");
}
