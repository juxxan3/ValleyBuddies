using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Monsters;
using ValleyBuddies.Systems.Effects;

namespace ValleyBuddies.Systems.Duo;

/// <summary>
/// What the companions who fight from afar throw in an ordinary fight: each of them something of theirs, which is seen to fly,
/// to arrive and to break. The host decides, and in a farm with more players everybody sees it.
/// </summary>
internal static class DuoShots
{
    private enum Lands { Ice, Sparks, Notes, Magic, Shadow, Lab }

    /// <param name="Item">What flies. Nothing: a note of music.</param>
    private readonly record struct Shot(string Item, Lands Ends, Color Trail, string Sound);

    private static readonly Dictionary<string, Shot> Own = new(StringComparer.Ordinal)
    {
        ["Sebastian"] = new("(O)84", Lands.Ice, new Color(150, 200, 255), "crystal"),               // a frozen tear
        ["Maru"] = new("(O)787", Lands.Sparks, new Color(255, 236, 120), "crystal"),                // a battery
        ["Sam"] = new(string.Empty, Lands.Notes, new Color(255, 214, 110), "toyPiano"),
        ["Wizard"] = new("(O)66", Lands.Magic, new Color(214, 140, 255), "wand"),                   // an amethyst
        ["Krobus"] = new("(O)769", Lands.Shadow, new Color(176, 120, 240), "shadowpeep"),           // essence of the void
        ["Demetrius"] = new("(O)351", Lands.Lab, new Color(150, 240, 170), "slosh")                 // a bottle of the laboratory
    };

    private static readonly Shot Anybody = new("(O)80", Lands.Magic, new Color(220, 236, 255), "crystal");

    /// <summary>
    /// Throws it, and calls <paramref name="hits"/> when it arrives, if the enemy is still there. The rocks in the way do not
    /// matter: it flies over them.
    /// </summary>
    internal static void Throw(GameLocation place, NPC who, Monster enemy, Action hits)
    {
        Shot shot = Own.TryGetValue(who.Name, out Shot own) ? own : Anybody;
        Vector2 from = who.getStandingPosition() - new Vector2(0f, 44f);
        Point body = enemy.GetBoundingBox().Center;
        var to = new Vector2(body.X, body.Y - 10f);
        float far = Vector2.Distance(from, to);
        int ticks = Math.Clamp((int)(far / 17f), 8, 24);
        float height = 18f + far * 0.12f;

        if (shot.Item.Length == 0)
        {
            LittleThings.Throw(place, Little.Note, from, to, ticks, height, 3.4f);
            LittleThings.Throw(place, Little.Note, from + new Vector2(0f, 14f), to, ticks + 3, height * 0.4f, 2.6f);
        }
        else
        {
            ParsedItemData thing = ItemRegistry.GetDataOrErrorItem(shot.Item);
            LittleThings.Toss(place, thing.GetTextureName(), thing.GetSourceRect(), from, to, ticks, height, 3f, shot.Trail);
        }

        DelayedAction.functionAfterDelay(() =>
        {
            Land(place, to, shot);
            if (enemy.Health > 0 && place.characters.Contains(enemy))
                hits();
        }, (int)(ticks * 16.7f));
    }

    private static void Land(GameLocation place, Vector2 at, Shot shot)
    {
        if (Game1.soundBank?.Exists(shot.Sound) == true)
            place.playSound(shot.Sound);
        switch (shot.Ends)
        {
            case Lands.Ice:
                LittleThings.SnowBurst(place, at);
                break;
            case Lands.Notes:
                for (int i = 0; i < 3; i++)
                    LittleThings.Notes(place, at + new Vector2((i - 1) * 24f, i == 1 ? -20f : 0f), i, Color.White);
                break;
            case Lands.Shadow:
                LittleThings.Puffs(place, at, new Color(96, 62, 150), 3, 3.4f);
                break;
            case Lands.Lab:
                LittleThings.Splash(place, at + new Vector2(0f, 14f), 3f);
                LittleThings.Bubbles(place, at, 4);
                break;
        }
        LittleThings.Sparkles(place, at, shot.Ends is Lands.Magic or Lands.Sparks ? 6 : 3, shot.Trail, 34f);
    }
}
