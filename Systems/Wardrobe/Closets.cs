using System;
using System.Collections.Generic;
using System.Globalization;
using StardewValley;
using StardewValley.Inventories;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// The clothes that were made for the neighbours are theirs: each of them has a closet, which the farm keeps like the
/// shelves of <see cref="WardrobeModule"/>. Every night it is decided what they will wear the next day. What you choose for
/// them in the fitting room always wins, and what is theirs never ends up in your bag.
/// </summary>
internal static class Closets
{
    private const string Closet = "juxxan.valleybuddies/Closet/", TheirsKey = "juxxan.valleybuddies/Theirs", ChosenKey = "juxxan.valleybuddies/Chosen";

    /// <summary>How often they wear something made for them instead of their usual clothes, in each of its places.</summary>
    private const double Fondness = 0.45;

    /// <summary>Whether a garment belongs to a neighbour and not to a player.</summary>
    internal static bool IsTheirs(Item? item) => item?.modData.ContainsKey(TheirsKey) == true;

    /// <summary>Something of theirs that they can change when they like: a player has not chosen it.</summary>
    private static bool IsTheirChoice(Item item) => IsTheirs(item) && !item.modData.ContainsKey(ChosenKey);

    /// <summary>The day something of theirs arrived, or will arrive.</summary>
    private static int DayOf(Item item)
        => item.modData.TryGetValue(TheirsKey, out string? text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int day) ? day : 0;

    private static Inventory? Of(string who, bool create = false)
    {
        FarmerTeam? team = Game1.player?.team;
        if (team == null)
            return null;
        if (create)
            return team.GetOrCreateGlobalInventory(Closet + who);
        return team.globalInventories.TryGetValue(Closet + who, out Inventory closet) ? closet : null;
    }

    /// <summary>What a neighbour has in the closet and has arrived already.</summary>
    internal static IEnumerable<Item> In(string who)
    {
        if (Of(who) is not { } closet)
            yield break;
        foreach (Item? item in closet)
        {
            if (item != null && DayOf(item) <= Game1.Date.TotalDays)
                yield return item;
        }
    }

    internal static bool Has(string who, Item piece) => Of(who)?.Contains(piece) == true;

    /// <summary>Something was made for them: it is theirs from this day on.</summary>
    internal static void Give(string who, Item piece, int day)
    {
        piece.modData[TheirsKey] = day.ToString(CultureInfo.InvariantCulture);
        Keep(who, piece);
    }

    /// <summary>Back in the closet.</summary>
    internal static void Keep(string who, Item piece)
    {
        piece.modData.Remove(ChosenKey);
        Of(who, create: true)?.Add(piece);
    }

    /// <summary>Out of the closet, for a player to put it on them.</summary>
    internal static bool Take(string who, Item piece)
    {
        if (Of(who) is not { } closet || !closet.Remove(piece))
            return false;
        piece.modData[ChosenKey] = "1";
        return true;
    }

    /// <summary>They put it on right away, unless a player has chosen something else for that place.</summary>
    internal static void WearNow(string who, Item piece)
    {
        if (Garments.SlotOf(piece) is not { } slot || WardrobeModule.Wearing(who, slot) is { } now && !IsTheirChoice(now) || Of(who)?.Remove(piece) != true)
            return;
        if (WardrobeModule.PutOn(who, piece) is { } before)
            Keep(who, before);
    }

    /// <summary>
    /// While the farm sleeps, every neighbour with a closet chooses what to wear tomorrow. What arrives that day is put on for
    /// sure; for the rest, sometimes something made for them and sometimes their own clothes.
    /// </summary>
    internal static void ChooseForTomorrow()
    {
        if (Game1.player?.team is not { } team)
            return;
        var people = new HashSet<string>(StringComparer.Ordinal);
        foreach (string key in team.globalInventories.Keys)
        {
            if (key.StartsWith(Closet, StringComparison.Ordinal))
                people.Add(key[Closet.Length..]);
            else if (key.StartsWith(WardrobeModule.Shelf, StringComparison.Ordinal))
                people.Add(key[WardrobeModule.Shelf.Length..]);         // the closet may be empty because it is all on
        }

        bool isAllowed = TogetherOptions.Current.NeighborsWearYours, hasChanged = false;
        int tomorrow = Game1.Date.TotalDays + 1;
        foreach (string who in people)
        {
            Random dice = Utility.CreateDaySaveRandom(Game1.hash.GetDeterministicHashCode(who), 1123);
            foreach (WearSlot slot in Enum.GetValues<WearSlot>())
                hasChanged |= Choose(who, slot, tomorrow, isAllowed, dice);
        }
        if (hasChanged)
            WardrobeModule.Announce();
    }

    private static bool Choose(string who, WearSlot slot, int tomorrow, bool isAllowed, Random dice)
    {
        Item? now = WardrobeModule.Wearing(who, slot);
        if (now != null && !IsTheirChoice(now))
            return false;
        var clothes = new List<Item>();
        if (now != null)
            clothes.Add(now);
        if (Of(who) is { } closet)
        {
            foreach (Item? item in closet)
            {
                if (item != null && Garments.SlotOf(item) == slot && DayOf(item) <= tomorrow)
                    clothes.Add(item);
            }
        }
        if (clothes.Count == 0)
            return false;

        Item? chosen = null;
        bool isInTheMood = dice.NextDouble() < Fondness;
        int any = dice.Next(clothes.Count);
        if (isAllowed)
            chosen = clothes.Find(item => DayOf(item) == tomorrow) ?? (isInTheMood ? clothes[any] : null);
        if (ReferenceEquals(chosen, now))
            return false;
        if (now != null && WardrobeModule.TakeOff(who, slot, tell: false) is { } before)
            Keep(who, before);
        if (chosen != null && Of(who)?.Remove(chosen) == true)
            WardrobeModule.PutOn(who, chosen, tell: false);
        return true;
    }
}
