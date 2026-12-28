using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Utilities;

/// <summary>
/// All the dots of a picture, as it is seen. The phone keeps some pictures of the game with a margin that is never shown, and there
/// asking for a whole picture without saying its size fails, because the margin would come along.
/// </summary>
internal static class Pixels
{
    internal static T[] Read<T>(Texture2D picture) where T : struct
    {
        var dots = new T[picture.Width * picture.Height];
        picture.GetData(0, new Rectangle(0, 0, picture.Width, picture.Height), dots, 0, dots.Length);
        return dots;
    }

    internal static void Write<T>(Texture2D picture, T[] dots) where T : struct =>
        picture.SetData(0, new Rectangle(0, 0, picture.Width, picture.Height), dots, 0, dots.Length);
}
