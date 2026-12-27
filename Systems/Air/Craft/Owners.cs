using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Land;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>
/// The plane that each neighbor has bought, its colors and who sits next to them. For whoever nobody has thought of, like the
/// people of other mods, the plane goes with their way of being and the colors are the ones of their clothes and their hair.
/// </summary>
internal static class Owners
{
    private static readonly Dictionary<string, (string Plane, int Main, int Trim)> Known = new(StringComparer.Ordinal)
    {
        ["Abigail"] = ("swallow", Dyes.Violet, Dyes.Night), ["Alex"] = ("swallow", Dyes.Green, Dyes.Gold), ["Caroline"] = ("manta", Dyes.Leaf, Dyes.Cream),
        ["Clint"] = ("stork", Dyes.Iron, Dyes.Orange), ["Demetrius"] = ("stork", Dyes.White, Dyes.Green), ["Elliott"] = ("stork", Dyes.Red, Dyes.Gold),
        ["Emily"] = ("manta", Dyes.Blue, Dyes.Red), ["Evelyn"] = ("ladybug", Dyes.Pink, Dyes.Cream), ["George"] = ("stork", Dyes.Clay, Dyes.Iron),
        ["Gus"] = ("whale", Dyes.Orange, Dyes.Cream), ["Haley"] = ("ladybug", Dyes.Pink, Dyes.White), ["Harvey"] = ("stork", Dyes.Green, Dyes.Cream),
        ["Jodi"] = ("ladybug", Dyes.Orange, Dyes.Cream), ["Kent"] = ("swallow", Dyes.Leaf, Dyes.Iron), ["Leah"] = ("manta", Dyes.Orange, Dyes.Leaf),
        ["Lewis"] = ("stork", Dyes.Gold, Dyes.Green), ["Linus"] = ("manta", Dyes.Wood, Dyes.Leaf), ["Marnie"] = ("whale", Dyes.Clay, Dyes.Cream),
        ["Maru"] = ("star", Dyes.White, Dyes.Red), ["Pam"] = ("ladybug", Dyes.Violet, Dyes.Cream), ["Penny"] = ("whale", Dyes.Cloud, Dyes.Orange),
        ["Pierre"] = ("stork", Dyes.Cream, Dyes.Green), ["Robin"] = ("stork", Dyes.Wood, Dyes.Orange), ["Sam"] = ("star", Dyes.Blue, Dyes.Gold),
        ["Sandy"] = ("manta", Dyes.Pink, Dyes.Gold), ["Sebastian"] = ("swallow", Dyes.Night, Dyes.Violet), ["Shane"] = ("ladybug", Dyes.Blue, Dyes.White),
        ["Willy"] = ("whale", Dyes.Teal, Dyes.Cream), ["Wizard"] = ("star", Dyes.Violet, Dyes.Gold)
    };

    /// <summary>What some of them had done in the workshop: the color of the drawing, the drawing, the ornament and the trail.</summary>
    private static readonly Dictionary<string, (int Second, string Pattern, string Charm, string Trail)> Dressed = new(StringComparer.Ordinal)
    {
        ["Abigail"] = (Dyes.Pink, "flames", "bat", "magic"), ["Alex"] = (Dyes.White, "stripes", "flag", "smoke"), ["Caroline"] = (Dyes.Green, "waves", "sunflower", "petals"),
        ["Clint"] = (Dyes.Red, "plain", "lantern", "sparks"), ["Demetrius"] = (Dyes.Green, "checks", "none", "bubbles"), ["Elliott"] = (Dyes.Cream, "waves", "koi", "smoke"),
        ["Emily"] = (Dyes.Violet, "stars", "crystal", "rainbow"), ["Evelyn"] = (Dyes.Red, "dots", "sunflower", "petals"), ["George"] = (Dyes.Iron, "plain", "none", "puffs"),
        ["Gus"] = (Dyes.Red, "checks", "none", "puffs"), ["Haley"] = (Dyes.Red, "hearts", "sunflower", "petals"), ["Harvey"] = (Dyes.White, "plain", "owl", "puffs"),
        ["Jodi"] = (Dyes.Gold, "quilt", "none", "puffs"), ["Kent"] = (Dyes.Green, "bands", "none", "smoke"), ["Leah"] = (Dyes.Gold, "waves", "owl", "leaves"),
        ["Lewis"] = (Dyes.Violet, "stripes", "flag", "smoke"), ["Linus"] = (Dyes.Green, "quilt", "owl", "leaves"), ["Marnie"] = (Dyes.Orange, "quilt", "hen", "puffs"),
        ["Maru"] = (Dyes.Blue, "stars", "crystal", "sparks"), ["Pam"] = (Dyes.Pink, "bands", "flag", "smoke"), ["Penny"] = (Dyes.White, "clouds", "cloud", "petals"),
        ["Pierre"] = (Dyes.Gold, "stripes", "flag", "smoke"), ["Robin"] = (Dyes.Blond, "bands", "owl", "leaves"), ["Sam"] = (Dyes.Night, "flames", "none", "sparks"),
        ["Sandy"] = (Dyes.Orange, "waves", "none", "petals"), ["Sebastian"] = (Dyes.Violet, "stars", "slime", "smoke"), ["Shane"] = (Dyes.White, "plain", "hen", "puffs"),
        ["Willy"] = (Dyes.Blue, "waves", "koi", "bubbles"), ["Wizard"] = (Dyes.Gold, "stars", "bat", "magic")
    };

    private static int ExtraOf(string name) => Dressed.TryGetValue(name, out var own)
        ? Paint.Pack(own.Second, Math.Max(0, Array.IndexOf(Livery.Names, own.Pattern)), Math.Max(0, Array.FindIndex(Charms.All, each => each.Name == own.Charm)), Math.Max(0, Array.FindIndex(Charms.Wakes, each => each.Name == own.Trail))) : 0;

    /// <summary>For whoever comes from another mod: a drawing in the color of their details, that is always the same one, and smoke.</summary>
    private static Paint Dress(string name, Paint paint)
    {
        int dice = Math.Abs(Game1.hash.GetDeterministicHashCode("dress " + name));
        return paint.WithSecond(paint.Trim).WithPattern(dice % Livery.Count).WithTrail(1 + dice / 16 % 2);
    }

    /// <summary>Who goes with whom. With several, one each day.</summary>
    private static readonly Dictionary<string, string[]> Along = new(StringComparer.Ordinal)
    {
        ["George"] = new[] { "Evelyn" }, ["Penny"] = new[] { "Vincent", "Jas" }, ["Jodi"] = new[] { "Vincent" }, ["Marnie"] = new[] { "Jas" }, ["Robin"] = new[] { "Demetrius" }
    };

    private static readonly Dictionary<string, (Plane, Paint)> Thought = new(StringComparer.Ordinal);

    internal static void Forget() => Thought.Clear();

    public static (Plane Plane, Paint Paint) Of(NPC who)
    {
        if (Known.TryGetValue(who.Name, out var own))
            return (Fleet.Of(own.Plane), new Paint(own.Main, own.Trim, ExtraOf(who.Name)));
        if (Thought.TryGetValue(who.Name, out var known))
            return known;
        // the bold ones go fast, the shy ones without a sound, and the calm ones in whatever has always worked
        int dice = Math.Abs(Game1.hash.GetDeterministicHashCode("plane " + who.Name)) % 6;
        string id = who.Manners == NPC.rude ? (dice < 4 ? "swallow" : "star") : who.SocialAnxiety == NPC.shy ? (dice < 4 ? "manta" : "whale") : dice switch { 0 or 1 => "stork", 2 or 3 => "ladybug", 4 => "whale", _ => "star" };
        return Thought[who.Name] = (Fleet.Of(id), Dress(who.Name, Clothes(who) ?? Fleet.Of(id).Fresh));
    }

    public static NPC? SecondOf(NPC who)
    {
        if (!Along.TryGetValue(who.Name, out string[]? names))
            return null;
        return Game1.getCharacterFromName(names[Game1.Date.TotalDays % names.Length]);
    }

    /// <summary>The color of the clothes of somebody and, for the details, the one of their hair.</summary>
    private static Paint? Clothes(NPC who)
    {
        if (who.Sprite is not { Texture: { IsDisposed: false } sheet } sprite || sprite.SpriteHeight < 24)
            return null;
        Dots.Sheet dots = Dots.Of(sheet);
        var front = new Rectangle(0, 0, sprite.SpriteWidth, sprite.SpriteHeight);
        if (!dots.Has(front))
            return null;
        uint[] art = Dots.Cut(dots, front);
        int wide = front.Width, tall = front.Height, main = Most(art, wide, tall * 18 / 32, tall * 27 / 32, -1);
        return main < 0 ? null : new Paint(main, Most(art, wide, tall * 3 / 32, tall * 10 / 32, main) is >= 0 and var trim ? trim : Dyes.Cream);
    }

    /// <summary>The dye of the shop that looks most like some rows of a drawing.</summary>
    /// <param name="but">The one that is taken already.</param>
    private static int Most(uint[] art, int wide, int from, int to, int but)
    {
        Span<int> votes = stackalloc int[Fleet.Colors.Length];
        votes.Clear();
        for (int k = from * wide; k < Math.Min(art.Length, to * wide); k++)
        {
            uint c = art[k];
            int r = (int)(c & 255), g = (int)(c >> 8 & 255), b = (int)(c >> 16 & 255);
            if (c >> 24 < 128 || r + g + b < 110)
                continue;                                   // nothing, or the outline
            int best = -1, least = int.MaxValue;
            for (int n = 0; n < Fleet.Colors.Length; n++)
            {
                if (Fleet.Colors[n] == but)
                    continue;
                for (int tone = 2; tone <= 4; tone++)
                {
                    uint d = Dyes.Of(Fleet.Colors[n], tone);
                    int dr = r - (int)(d & 255), dg = g - (int)(d >> 8 & 255), db = b - (int)(d >> 16 & 255), off = dr * dr + dg * dg + db * db;
                    if (off < least)
                        (best, least) = (n, off);
                }
            }
            if (best >= 0)
                votes[best]++;
        }
        int most = 0, chosen = -1;
        for (int n = 0; n < votes.Length; n++)
        {
            if (votes[n] > most)
                (chosen, most) = (Fleet.Colors[n], votes[n]);
        }
        return chosen;
    }
}
