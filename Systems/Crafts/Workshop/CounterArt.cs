using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The paintings of the counter: the shop, with three holes where the street is seen; the counter itself, that hides the feet
/// of whoever is waiting; and, on a sheet of their own, the things that stand on it.
/// </summary>
internal static class CounterArt
{
    internal static Texture2D Paint => WardrobeModule.Art("assets/workshop/counter.png");

    internal static Texture2D Bits => WardrobeModule.Art("assets/workshop/counter_bits.png");

    internal static readonly Rectangle Shop = new(0, 0, 480, 260), Top = new(0, 260, 480, 116);

    internal static readonly Rectangle
        Base = new(0, 133, 64, 30), Needle = new(98, 133, 7, 20), Pan = new(0, 164, 50, 18), Arm = new(93, 183, 90, 7), Coin = new(184, 183, 12, 7), CoinFace = new(0, 183, 11, 11), Purse = new(65, 133, 32, 30),
        Till = new(70, 0, 80, 68), Drawer = new(186, 164, 68, 12), Crank = new(156, 0, 12, 33), Reel = new(0, 0, 8, 132), Glass = new(12, 183, 56, 11), Bell = new(150, 164, 17, 15), BellDown = new(168, 164, 17, 15),
        Slate = new(169, 0, 66, 32), ChalkCoins = new(69, 183, 11, 9), Maybe = new(206, 133, 19, 19), Stick = new(151, 0, 4, 60),
        Leaf = new(9, 0, 60, 76), Open = new(236, 0, 19, 22), DoorBell = new(136, 164, 13, 17), SmallTag = new(81, 183, 11, 9), Tag = new(51, 164, 42, 18);

    /// <summary>The keys of the till: a lot cheaper, cheaper, the usual price, dearer, a lot dearer.</summary>
    internal static readonly Rectangle[] Keys = { new(226, 133, 13, 17), new(240, 133, 13, 17), new(94, 164, 13, 17), new(108, 164, 13, 17), new(122, 164, 13, 17) };

    /// <summary>The paddles of those who would take it, each of a color.</summary>
    internal static readonly Rectangle[] Yes = { new(106, 133, 19, 19), new(126, 133, 19, 19), new(146, 133, 19, 19), new(166, 133, 19, 19), new(186, 133, 19, 19) };
}
