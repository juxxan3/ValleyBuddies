using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Duo;

/// <summary>What is seen in the world when two friends strike together.</summary>
internal enum DuoShape { Blades, Ball, Hammer, Bombs, Wave, Ride, Herd, Flock, Pulse, Rain, Bloom, Storm, Runes, Void, Concert, Shout, Photo, Whirl }

/// <summary>
/// The strike of a companion: what it looks like, its two colors, the face they make when it starts and the pictures of their
/// own sheet they move with (the guitar of Sam, the camera of Haley). <c>With</c> is what flies, falls or runs in it.
/// </summary>
internal sealed record DuoArt(string Key, DuoShape Shape, Color Light, Color Deep, int Face, int[] Pose, int PoseMs = 120, float Power = 1f, float Heal = 0f, int Stun = 0, string With = "")
{
    /// <summary>How it is called.</summary>
    internal string Name => I18n.Get("duo.name." + Key);
}

/// <summary>One strike for each neighbor, and one for each way of being for everybody else.</summary>
internal static class DuoArts
{
    private static readonly int[] Still = Array.Empty<int>();

    private static readonly Dictionary<string, DuoArt> Own = new(StringComparer.Ordinal)
    {
        // those who like a fight
        ["Abigail"] = new("Abigail", DuoShape.Blades, new Color(214, 140, 255), new Color(70, 26, 110), 5, new[] { 48, 49, 34, 35 }, 110, With: "(O)66"),
        ["Alex"] = new("Alex", DuoShape.Ball, new Color(255, 170, 76), new Color(112, 40, 22), 3, new[] { 16, 17, 18, 19, 20, 21, 22, 23 }, 80),
        ["Kent"] = new("Kent", DuoShape.Blades, new Color(176, 222, 130), new Color(32, 62, 40), 5, new[] { 17 }, With: "(O)84"),
        ["Marlon"] = new("Marlon", DuoShape.Blades, new Color(226, 232, 244), new Color(58, 40, 48), 0, new[] { 8 }, With: "(O)72"),

        // those who work with their hands
        ["Clint"] = new("Clint", DuoShape.Hammer, new Color(255, 176, 72), new Color(84, 34, 22), 3, Still, Power: 1.1f, With: "iron"),
        ["Robin"] = new("Robin", DuoShape.Hammer, new Color(255, 200, 96), new Color(116, 58, 20), 1, new[] { 24, 25, 26, 27 }, 110, With: "wood"),
        ["Dwarf"] = new("Dwarf", DuoShape.Bombs, new Color(255, 150, 60), new Color(80, 22, 30), 0, Still, With: "(O)287 (O)288 (O)286"),
        ["Willy"] = new("Willy", DuoShape.Wave, new Color(120, 214, 255), new Color(20, 58, 112), 3, Still, With: "(O)139 (O)130 (O)148 (O)145 (O)715"),
        ["Pam"] = new("Pam", DuoShape.Ride, new Color(255, 214, 110), new Color(98, 52, 92), 3, new[] { 30, 31 }, 220, Power: 1.15f, With: "bus"),
        ["Shane"] = new("Shane", DuoShape.Herd, new Color(150, 200, 255), new Color(40, 40, 92), 8, new[] { 28, 29 }, 200, With: "White Chicken|Blue Chicken|Brown Chicken|White Chicken|Void Chicken"),

        // those who look after you
        ["Penny"] = new("Penny", DuoShape.Flock, new Color(255, 214, 140), new Color(120, 52, 44), 1, Still, Heal: 0.22f, With: "books"),
        ["Harvey"] = new("Harvey", DuoShape.Pulse, new Color(130, 255, 176), new Color(18, 74, 62), 7, Still, Power: 0.75f, Heal: 0.4f),
        ["Gus"] = new("Gus", DuoShape.Rain, new Color(255, 190, 92), new Color(110, 44, 24), 1, new[] { 24, 25, 26 }, 140, Power: 0.85f, Heal: 0.25f, With: "(O)206 (O)224 (O)211 (O)195 (O)206 (O)233 (O)218"),
        ["Evelyn"] = new("Evelyn", DuoShape.Rain, new Color(255, 176, 176), new Color(120, 32, 60), 1, new[] { 20 }, Power: 0.7f, Heal: 0.35f, With: "(O)223 (O)223 (O)591 (O)223 (O)597 (O)223"),
        ["Jodi"] = new("Jodi", DuoShape.Hammer, new Color(255, 160, 200), new Color(96, 30, 84), 3, new[] { 19, 20, 21, 22, 23 }, 110, Heal: 0.15f, With: "pan"),
        ["Caroline"] = new("Caroline", DuoShape.Bloom, new Color(150, 240, 170), new Color(30, 78, 84), 1, Still, Power: 0.8f, Heal: 0.3f, With: "(O)597 (O)591 (O)593 (O)376 (O)595"),
        ["Pierre"] = new("Pierre", DuoShape.Rain, new Color(255, 206, 120), new Color(110, 52, 44), 3, new[] { 23 }, With: "(O)190 (O)276 (O)254 (O)24 (O)270 (O)192 (O)266"),
        ["Lewis"] = new("Lewis", DuoShape.Rain, new Color(255, 222, 96), new Color(74, 70, 22), 3, new[] { 26 }, With: "(O)789 (O)GoldCoin (O)336 (O)GoldCoin (O)335 (O)GoldCoin"),

        // those who know things
        ["Maru"] = new("Maru", DuoShape.Storm, new Color(132, 222, 255), new Color(44, 30, 104), 5, new[] { 16, 17, 18, 19, 20, 21, 22, 23 }, 70),
        ["Demetrius"] = new("Demetrius", DuoShape.Bombs, new Color(170, 255, 120), new Color(30, 78, 50), 7, new[] { 22 }, Stun: 700, With: "flasks"),
        ["Sebastian"] = new("Sebastian", DuoShape.Ride, new Color(140, 156, 255), new Color(34, 20, 66), 5, Still, With: "motorcycle"),
        ["Sam"] = new("Sam", DuoShape.Concert, new Color(255, 214, 84), new Color(168, 34, 60), 1, new[] { 20, 21, 22, 23 }, 100),
        ["Wizard"] = new("Wizard", DuoShape.Runes, new Color(206, 130, 255), new Color(44, 20, 86), 1, new[] { 16 }, Power: 1.15f),
        ["Krobus"] = new("Krobus", DuoShape.Void, new Color(190, 120, 255), new Color(18, 12, 34), 5, Still, Power: 1.1f),

        // those who go their own way
        ["Emily"] = new("Emily", DuoShape.Flock, new Color(120, 232, 255), new Color(150, 24, 70), 7, new[] { 18, 22, 19, 23 }, 130, Heal: 0.12f, With: "parrots"),
        ["Haley"] = new("Haley", DuoShape.Photo, new Color(255, 236, 150), new Color(178, 60, 120), 1, new[] { 30, 31 }, 260, Stun: 1600),
        ["Elliott"] = new("Elliott", DuoShape.Wave, new Color(140, 236, 226), new Color(112, 28, 44), 3, new[] { 32, 33, 34 }, 200, With: "(O)372 (O)393 (O)397 (O)152 (O)394"),
        ["Leah"] = new("Leah", DuoShape.Whirl, new Color(180, 236, 104), new Color(110, 48, 22), 5, new[] { 16, 17, 18, 19 }, 110, With: "leaves"),
        ["Linus"] = new("Linus", DuoShape.Ride, new Color(255, 206, 110), new Color(82, 48, 26), 1, Still, With: "bear"),
        ["Sandy"] = new("Sandy", DuoShape.Whirl, new Color(255, 210, 120), new Color(150, 40, 96), 1, new[] { 16, 17 }, 200, With: "sand"),
        ["George"] = new("George", DuoShape.Shout, new Color(255, 146, 110), new Color(48, 56, 44), 3, new[] { 20 }, Stun: 1200),
        ["Marnie"] = new("Marnie", DuoShape.Herd, new Color(180, 226, 110), new Color(112, 44, 26), 1, new[] { 28, 29, 30, 31 }, 120, With: "Brown Cow|Goat|Pig|White Cow|White Chicken|Goat")
    };

    private static readonly Dictionary<CaveArchetype, DuoArt> Ways = new()
    {
        [CaveArchetype.Vanguard] = new("blades", DuoShape.Blades, new Color(255, 206, 120), new Color(96, 32, 36), 5, Still, With: "(O)72"),
        [CaveArchetype.MinerArtisan] = new("hammer", DuoShape.Hammer, new Color(255, 190, 90), new Color(84, 44, 28), 5, Still, With: "hammer"),
        [CaveArchetype.SupportHealer] = new("bloom", DuoShape.Bloom, new Color(255, 190, 220), new Color(96, 40, 90), 1, Still, Power: 0.8f, Heal: 0.3f, With: "(O)597 (O)591 (O)593 (O)376 (O)595"),
        [CaveArchetype.TechnicalArcane] = new("storm", DuoShape.Storm, new Color(140, 210, 255), new Color(40, 36, 100), 5, Still),
        [CaveArchetype.CautiousFortune] = new("whirl", DuoShape.Whirl, new Color(255, 180, 214), new Color(70, 60, 120), 1, Still, With: "petals")
    };

    private static readonly DuoArt Family = new("family", DuoShape.Blades, new Color(255, 214, 110), new Color(40, 66, 122), 5, Still, Power: 1.1f, Heal: 0.12f, With: "(O)72");

    /// <summary>Whether they can fight beside you at all: the little ones never do.</summary>
    internal static bool CanStrike(NPC who) => !CavePersonalityRegistry.ResolveProfile(who).IsChildProtected;

    internal static DuoArt Of(NPC who)
    {
        if (Own.TryGetValue(who.Name, out DuoArt? own))
            return own;
        if (GrownChildRegistryService.Instance.IsPlayerChildNpcName(who.Name))
            return Family;
        return Ways.GetValueOrDefault(CavePersonalityRegistry.ResolveProfile(who).Archetype, Ways[CaveArchetype.Vanguard]);
    }

    /// <summary>Everybody with a strike of their own, for the tests.</summary>
    internal static IEnumerable<string> Names => Own.Keys;
}
