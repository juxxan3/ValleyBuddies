using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// How a little one looks, whether they are a child of the player or a grandchild that is nobody for the game: lying down, crawling
/// or walking, and a little taller every so often.
/// </summary>
internal sealed class Little
{
    private const int WalksFrom = 28, CrawlsFrom = 14;

    private static readonly Dictionary<(Texture2D Sheet, int Lift), Texture2D> Taller = new();
    private static readonly int[] Cheer = { 0, 1, 2, 3, 2, 1 };

    private readonly Func<Texture2D?> _sheet;

    internal string Name { get; }
    internal bool IsBaby { get; }
    internal bool Crawls { get; }

    /// <summary>How many squares they have grown since they started walking.</summary>
    internal int Lift { get; }

    /// <summary>The drawing of the game they are made from, so that the other players can load it too.</summary>
    internal string Asset { get; }

    private Little(string name, string asset, Func<Texture2D?> sheet, bool isBaby, bool crawls, int lift) => (Name, Asset, _sheet, IsBaby, Crawls, Lift) = (name, asset, sheet, isBaby, crawls, lift);

    internal static Little Of(Child child) => new(child.displayName, child.Sprite?.textureName.Value is { Length: > 0 } asset ? asset : "Characters\\Toddler", () => child.Sprite?.Texture, child.Age < 3, child.Age == 2, LiftOf(child));

    /// <param name="days">How long ago they were born.</param>
    /// <param name="growsFor">In how many days they reach their height.</param>
    internal static Little Of(string name, bool isGirl, bool isDark, int days, int growsFor = 56)
    {
        bool isBaby = days < WalksFrom;
        string asset = "Characters\\" + (isBaby ? "Baby" : isGirl ? "Toddler_girl" : "Toddler") + (isDark ? "_dark" : string.Empty);
        return new Little(name, asset, () => Game1.content.Load<Texture2D>(asset), isBaby, days >= CrawlsFrom, isBaby ? 0 : LiftAfter(days - WalksFrom, growsFor));
    }

    /// <summary>Somebody who already walks, as another player sees them.</summary>
    internal static Little Of(string name, string asset, int lift) => new(name, asset, () => Game1.content.Load<Texture2D>(asset), false, false, Math.Clamp(lift, 0, 3));

    // ------------------------------------------------------------------ taller and taller
    /// <summary>The height is reached in four steps, so that it can be noticed from one week to the next.</summary>
    internal static int LiftAfter(int days, int growsFor) => Math.Clamp(days * 4 / Math.Max(4, growsFor), 0, 3);

    internal static int LiftOf(Child child) => !ChildhoodModule.IsOn || child.Age < 3 ? 0 : LiftAfter(child.daysOld.Value - 55, Math.Max(8, ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56));

    /// <summary>
    /// The same drawing with one, two or three more rows of trousers and shirt: whichever rows of the lower half look most like the
    /// one under them, so that no button and no mouth is stretched.
    /// </summary>
    internal static Texture2D Stretch(Texture2D sheet, int lift)
    {
        const int wide = 16, tall = 32;
        if (lift <= 0 || sheet.IsDisposed || sheet.Width < 64 || sheet.Height < 192)
            return sheet;
        if (Taller.TryGetValue((sheet, lift), out Texture2D? known) && !known.IsDisposed)
            return known;
        var from = new Color[sheet.Width * sheet.Height];
        // on a phone the drawings of the game have a margin around them, and only a piece of one can be read
        sheet.GetData(0, new Rectangle(0, 0, sheet.Width, sheet.Height), from, 0, from.Length);
        var to = new Color[from.Length];
        Array.Copy(from, to, from.Length);
        for (int fy = 0; fy + tall <= sheet.Height; fy += tall)
        {
            for (int fx = 0; fx + wide <= sheet.Width; fx += wide)
            {
                int top = tall, foot = -1;
                for (int y = 0; y < tall; y++)
                {
                    for (int x = 0; x < wide; x++)
                    {
                        if (from[(fy + y) * sheet.Width + fx + x].A <= 0)
                            continue;
                        top = Math.Min(top, y);
                        foot = y;
                    }
                }
                if (foot < 0)
                    continue;
                int many = Math.Min(lift, top);
                var twice = new HashSet<int>();
                for (int k = 0; k < many; k++)
                {
                    int best = -1, least = int.MaxValue;
                    for (int y = Math.Max(top + 12, foot - 7); y < foot; y++)
                    {
                        if (twice.Contains(y) || twice.Contains(y - 1))
                            continue;
                        int apart = 0;
                        for (int x = 0; x < wide; x++)
                        {
                            Color a = from[(fy + y) * sheet.Width + fx + x], c = from[(fy + y + 1) * sheet.Width + fx + x];
                            apart += Math.Abs(a.R - c.R) + Math.Abs(a.G - c.G) + Math.Abs(a.B - c.B) + 2 * Math.Abs(a.A - c.A);
                        }
                        if (apart < least)
                            (best, least) = (y, apart);
                    }
                    if (best < 0)
                        break;
                    twice.Add(best);
                }
                int down = tall - 1;
                for (int y = tall - 1; y >= 0 && down >= 0; y--)
                {
                    for (int again = twice.Contains(y) ? 2 : 1; again > 0 && down >= 0; again--, down--)
                        Array.Copy(from, (fy + y) * sheet.Width + fx, to, (fy + down) * sheet.Width + fx, wide);
                }
            }
        }
        var taller = new Texture2D(Game1.graphics.GraphicsDevice, sheet.Width, sheet.Height);
        taller.SetData(to);
        return Taller[(sheet, lift)] = taller;
    }

    internal static void Forget()
    {
        foreach (Texture2D one in Taller.Values)
            one.Dispose();
        Taller.Clear();
    }

    // ------------------------------------------------------------------ how they are drawn
    internal Texture2D? Sheet => _sheet() is { IsDisposed: false } sheet ? IsBaby ? sheet : Stretch(sheet, Lift) : null;

    /// <summary>The piece of the sheet for what they are doing.</summary>
    /// <param name="isStill">Sitting down, if they do not walk yet.</param>
    internal Rectangle Piece(int facing, int step, double age, bool cheers = false, bool isStill = false)
    {
        if (!IsBaby)
        {
            int row = facing switch { 0 => 2, 1 => 1, 3 => 3, _ => 0 }, frame = cheers ? 16 + Cheer[(int)(age / 110) % 6] : row * 4 + step;
            return new Rectangle(frame % 4 * 16, frame / 4 * 32, 16, 32);
        }
        int crawl = !Crawls ? (int)(age / 480) % 4 : isStill || step < 0 ? cheers ? 44 + (int)(age / 170) % 3 : 40 + (int)(age / 340) % 4 : facing switch { 0 => 32, 1 => 28, 3 => 36, _ => 24 } + step;
        return new Rectangle(crawl % 4 * 22, crawl / 4 * 16, 22, 16);
    }

    /// <param name="size">The side of a square of theirs.</param>
    internal void Draw(SpriteBatch b, Vector2 feet, int facing, int step, float size, float strength, double age, bool cheers = false, float layer = 1f, bool isAsleep = false)
    {
        if (Sheet is not { } sheet)
            return;
        Rectangle piece = isAsleep ? new Rectangle((int)(age / 900) % 2 * 22, 16, 22, 16) : Piece(facing, step, age, cheers, isStill: step == 0);
        b.Draw(sheet, feet, piece, Color.White * strength, 0f, new Vector2(piece.Width / 2f, piece.Height), size, SpriteEffects.None, layer);
    }
}
