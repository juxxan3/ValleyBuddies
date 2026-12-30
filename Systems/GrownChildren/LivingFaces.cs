using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The portraits of the children are alive: they blink from time to time, and their mouth moves while their words are being written.
/// Only the picture changes. Nothing of the game is touched.
/// </summary>
internal static class LivingFaces
{
    private const int Still = 0, Shut = 1, Speaking = 2, BlinkTime = 130;

    private sealed class Face
    {
        internal WeakReference<Texture2D>? Picture;
        internal Color[][] Sheets = Array.Empty<Color[]>();
        internal int Shown;
        internal double Next;

        /// <summary>A blink every few seconds, and sometimes two in a row.</summary>
        internal bool Blinks(double now)
        {
            if (now < Next)
                return false;
            if (now < Next + BlinkTime)
                return true;
            Next = now + (Random.Shared.Next(5) == 0 ? 130 : Random.Shared.Next(2200, 4800));
            return false;
        }

        internal void Show(Texture2D picture, int sheet)
        {
            if (sheet == Shown || picture.IsDisposed || picture.Width * picture.Height != Sheets[sheet].Length)
                return;
            Shown = sheet;
            Pixels.Write(picture, Sheets[sheet]);
        }
    }

    // the pictures of the menus, and the faces of the children who walk around, by their name
    private static readonly List<Face> Pictures = new();
    private static readonly Dictionary<string, Face> People = new();

    /// <summary>A picture that can blink.</summary>
    internal static void Keep(Texture2D picture, Color[][] sheets)
    {
        Pictures.RemoveAll(static face => !face.Picture!.TryGetTarget(out Texture2D? old) || old.IsDisposed);
        Pictures.Add(new Face { Picture = new WeakReference<Texture2D>(picture), Sheets = sheets, Next = Now + Random.Shared.Next(900, 3000) });
    }

    /// <summary>This picture becomes the portrait of a child of the town. One that the player brought from outside stays still.</summary>
    internal static void Belongs(string name, Texture2D picture)
    {
        Face? face = Pictures.Find(face => face.Picture!.TryGetTarget(out Texture2D? own) && ReferenceEquals(own, picture));
        if (face == null)
            People.Remove(name);
        else
            People[name] = new Face { Sheets = face.Sheets, Next = Now + Random.Shared.Next(900, 3000) };
    }

    internal static void Forget()
    {
        Pictures.Clear();
        People.Clear();
    }

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Update()
    {
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (menu == null)
            return;
        double now = Now;
        if (menu is DialogueBox box)
        {
            if (box.characterDialogue?.speaker is { Portrait: { } portrait } speaker && People.TryGetValue(speaker.Name, out Face? face))
                face.Show(portrait, face.Blinks(now) ? Shut : Speaks(box) ? Speaking : Still);
            return;
        }
        if (menu.GetType().Assembly != typeof(LivingFaces).Assembly)
            return;
        foreach (Face face in Pictures)
        {
            if (face.Picture!.TryGetTarget(out Texture2D? picture))
                face.Show(picture, face.Blinks(now) ? Shut : Still);
        }
    }

    /// <summary>The mouth follows the letters: it opens and closes every few of them and rests in the pauses.</summary>
    private static bool Speaks(DialogueBox box)
    {
        if (DevicePieces.IsMoving(box))
            return false;
        string words = DevicePieces.WordsOf(box);
        int at = DevicePieces.LettersOf(box);
        return at > 0 && at < words.Length - 1 && at / 4 % 2 == 0 && !char.IsPunctuation(words[at - 1]);
    }
}
