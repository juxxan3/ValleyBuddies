using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>What is said in the fitting room: everybody has their own words the first time, and their own colors always.</summary>
internal sealed partial class FittingMenu
{
    private const string DressedKey = "juxxan.valleybuddies/Dressed.";
    private const int FirstFriendship = 20;

    private object Names() => new { npcName = _who.displayName, playerName = GrownChildRegistryService.ResolveFarmerAddressName(_who, Game1.player) };

    private static CraftDesign? CraftOf(Item item)
        => CraftsModule.Registry is { } registry && registry.TryRead(item.ItemId, out _, out CraftDesign design, out _) ? design : null;

    private static string MakerOf(Item item)
        => CraftsModule.Registry is { } registry && registry.TryRead(item.ItemId, out _, out _, out CraftRecord record) ? record.Maker : string.Empty;

    private string Line(string key, int many) => I18n.Get($"wear.{key}.{1 + Game1.random.Next(many)}", Names());

    private void Greet()
    {
        bool isNew = !Game1.player.modData.ContainsKey(DressedKey + _who.Name);
        Say(isNew ? Line("hello.first", 2) : Line("hello", 4), CloudMood.Day);
    }

    /// <summary>What they think of it: what matters most to them is said first.</summary>
    private (string Line, CloudMood Mood, CloudBit Bit) React(Item item)
    {
        bool isCouple = CloudWheel.IsRomantic(_who);
        CloudBit heart = isCouple ? CloudBit.Heart : CloudBit.Star;
        if (Game1.player.modData.TryAdd(DressedKey + _who.Name, "1"))
        {
            Game1.player.changeFriendship(FirstFriendship, _who);
            _firsts.Add(_who.Name);
            string own = "wear.own." + _who.Name;
            return (I18n.Has(own) ? I18n.Get(own, Names()) : Line("first", 3), isCouple ? CloudMood.Love : CloudMood.Shiny, CloudBit.Heart);
        }
        if (IsLikeMine(item))
            return (Line("match", 3), isCouple ? CloudMood.Love : CloudMood.Shiny, CloudBit.Heart);

        CraftDesign? design = CraftOf(item);
        if (design?.Quality == CraftDesign.MasterQuality)
            return (Line("master", 3), CloudMood.Shiny, CloudBit.Sparkle);
        int chance = Game1.random.Next(3);
        if (chance > 0 && IsTheirColor(item))
            return (Line("color", 3), CloudMood.Sunny, heart);
        if (design != null && chance < 2)
        {
            string maker = MakerOf(item);
            return maker.Length > 0 && maker != Game1.player.Name
                ? (I18n.Get("wear.made_by." + (1 + Game1.random.Next(2)), new { maker }), CloudMood.Sunny, heart)
                : (Line("made", 6), isCouple ? CloudMood.Love : CloudMood.Sunny, heart);
        }
        return (Line(Garments.SlotOf(item)!.Value.ToString().ToLowerInvariant(), 3), CloudMood.Day, heart);
    }

    /// <summary>Whether you wear the very same thing right now.</summary>
    private static bool IsLikeMine(Item item)
    {
        Farmer me = Game1.player;
        return item switch
        {
            Hat => me.hat.Value?.ItemId == item.ItemId,
            Boots => me.boots.Value?.ItemId == item.ItemId,
            Clothing clothing => (clothing.clothesType.Value == Clothing.ClothesType.SHIRT ? me.shirtItem.Value : me.pantsItem.Value) is { } mine
                && mine.ItemId == clothing.ItemId && mine.clothesColor.Value == clothing.clothesColor.Value,
            _ => false,
        };
    }

    /// <summary>Whether a garment has one of the two colors of this person, those they carry in everything they do.</summary>
    private bool IsTheirColor(Item item)
    {
        Color main = CraftCooking.ColorOf(item);
        if (item is Clothing clothing && clothing.clothesType.Value == Clothing.ClothesType.PANTS)
            main = Utility.MultiplyColor(main, clothing.clothesColor.Value);
        Vector3 tone = BodyTones.Hsv(main);
        if (tone.Y < 0.22f || DuoArts.Of(_who) is not { } art)
            return false;
        return IsNear(tone, BodyTones.Hsv(art.Light)) || IsNear(tone, BodyTones.Hsv(art.Deep));

        static bool IsNear(Vector3 a, Vector3 b)
        {
            float far = MathF.Abs(a.X - b.X) % 1f;
            return b.Y > 0.2f && Math.Min(far, 1f - far) < 0.075f;
        }
    }

    /// <summary>Back in the world: they want to be seen, and the first time deserves its star.</summary>
    private static void AfterFitting(NPC who, HashSet<string> changed, HashSet<string> firsts)
    {
        foreach (string name in firsts)
        {
            if (WardrobeModule.IsDressed(name))
                SkyMoments.Tell(Game1.player, name, "wear");
        }
        if (!changed.Contains(who.Name) || !WardrobeModule.IsDressed(who.Name))
            return;
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || who.currentLocation != Game1.currentLocation)
                return;
            who.faceTowardFarmerForPeriod(2600, 6, faceAway: false, Game1.player);
            ModEntry.ConversationBridge.ShowCompanionBubble(who, I18n.Get("wear.out." + (1 + Game1.random.Next(3))), 3600);
        }, 420);
    }
}
