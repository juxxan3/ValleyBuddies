using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Tidy;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>What is said before going to sleep. All of it is true: what they did today, and what is coming tomorrow.</summary>
internal static class PillowTalk
{
    private static WorldDate Next
    {
        get => new() { TotalDays = Game1.Date.TotalDays + 1 };
    }

    private static readonly string[] Days = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };

    internal static bool IsFestivalTomorrow => Next is var next && Utility.isFestivalDay(next.DayOfMonth, next.Season);

    private static string Weather => DevicePieces.WeatherOf(Next);

    private static bool WillRain => Weather is Game1.weather_rain or Game1.weather_lightning or Game1.weather_green_rain;

    /// <summary>What they did today, in one sentence.</summary>
    internal static string TheirDay(NPC mate, Farmer me)
    {
        // what went wrong at home today is the first thing that anybody would talk about
        if (Mishaps.MishapModule.Memory(me, mate, isMorning: false) is { } memory)
            return memory;
        DayFacts day = DayFacts.Of(mate);
        (string key, int many) = day switch
        {
            { Kept: not Promise.None } => ("pillow.day.promise", 0),
            { Watered: > 3 } => ("pillow.day.watered", day.Watered),
            { Harvested: > 2 } => ("pillow.day.harvested", day.Harvested),
            { Petted: > 1 } => ("pillow.day.petted", day.Petted),
            { Gathered: > 1 } => ("pillow.day.gathered", day.Gathered),
            { WentToTown: true } => ("pillow.day.town", 0),
            _ => (Game1.isRaining ? "pillow.day.rain" : "pillow.day.home", 0)
        };
        return I18n.Get(key, new { playerName = EveningModule.NameFor(mate, me), count = many });
    }

    // ------------------------------------------------------------------ what they can do for you
    /// <summary>What can be promised for tomorrow, and nothing that could not be kept.</summary>
    internal static List<Promise> Offers(NPC mate, Farmer me)
    {
        var offers = new List<Promise>();
        // on the day of a festival everybody goes to it
        if (IsFestivalTomorrow || !ModEntry.Config.EnableSpouseLivingHome)
            return offers;
        Farm farm = Game1.getFarm();
        bool isHome = !LeavesTomorrow(mate);
        if (ModEntry.Config.EnableSpouseFarmChores && isHome)
        {
            if (!WillRain && farm.terrainFeatures.Values.Any(static each => each is HoeDirt { crop: { } crop } && !crop.dead.Value) && Next.Season != Season.Winter)
                offers.Add(Promise.Water);
            if (farm.getAllFarmAnimals().Count > 0)
                offers.Add(Promise.Animals);
        }
        if (isHome && TidyModule.IsOn && TidyModule.Messy(me, TidyTalk.AskedWhenMess).Count > 0)
            offers.Add(Promise.Chests);
        if (ModEntry.Config.EnableSpouseMorningBreakfast)
            offers.Add(Promise.BreakfastMine);
        if (isHome)
            offers.Add(Promise.Together);
        return offers;
    }

    /// <summary>Whether they have to go to town tomorrow, to work or to see somebody: that day they cannot help at the farm.</summary>
    internal static bool LeavesTomorrow(NPC mate)
    {
        WorldDate next = Next;
        string day = Days[next.DayOfMonth % 7];
        if (DevicePieces.HasDay(mate, $"marriage_{Utility.getSeasonKey(next.Season)}_{next.DayOfMonth}"))
            return true;
        bool isWorkDay = mate.Name switch { "Penny" => day is "Tue" or "Wed" or "Fri", "Maru" or "Harvey" => day is "Tue" or "Thu", _ => false };
        return isWorkDay && DevicePieces.HasDay(mate, "marriageJob") || !WillRain && DevicePieces.HasDay(mate, "marriage_" + day);
    }

    internal static readonly Promise[] Breakfasts = { Promise.BreakfastMine, Promise.BreakfastFish, Promise.BreakfastFarm, Promise.BreakfastLuck };

    // ------------------------------------------------------------------ something good to know
    /// <summary>What is worth knowing about tomorrow, the most useful first.</summary>
    internal static List<string> Hints(NPC mate, Farmer me)
    {
        var hints = new List<string>();
        WorldDate next = Next;
        if (IsFestivalTomorrow && FestivalName(next) is { } festival)
            hints.Add(I18n.Get("pillow.hint.festival", new { festival }));
        foreach ((string who, string? gift) in Birthdays(next, me))
            hints.Add(who == mate.displayName ? I18n.Get("pillow.hint.birthday.mine") : gift == null ? I18n.Get("pillow.hint.birthday.plain", new { npcName = who }) : I18n.Get("pillow.hint.birthday", new { npcName = who, gift }));
        if (Game1.dayOfMonth is 26 or 27 && Game1.season != Season.Winter && Game1.getFarm().terrainFeatures.Values.Any(static each => each is HoeDirt { crop: not null }))
            hints.Add(I18n.Get(Game1.dayOfMonth == 27 ? "pillow.hint.season.last" : "pillow.hint.season", new { season = Utility.getSeasonNameFromNumber(Game1.seasonIndex) }));
        if (RipeTomorrow() is var ripe and > 0)
            hints.Add(I18n.Get(ripe == 1 ? "pillow.hint.ripe.one" : "pillow.hint.ripe", new { count = ripe }));
        if (!IsFestivalTomorrow)
        {
            switch (Weather)
            {
                case Game1.weather_lightning:
                    hints.Add(I18n.Get("pillow.hint.storm"));
                    break;
                case Game1.weather_rain:
                    hints.Add(I18n.Get("pillow.hint.rain"));
                    break;
                case Game1.weather_snow:
                    hints.Add(I18n.Get("pillow.hint.snow"));
                    break;
            }
        }
        if (next.DayOfMonth % 7 is 5 or 0 && me.eventsSeen.Count > 0)
            hints.Add(I18n.Get("pillow.hint.cart"));
        return hints;
    }

    private static string? FestivalName(WorldDate day)
    {
        try
        {
            Dictionary<string, string> names = Game1.temporaryContent.Load<Dictionary<string, string>>("Data\\Festivals\\FestivalDates");
            return names.GetValueOrDefault(Utility.getSeasonKey(day.Season) + day.DayOfMonth);
        }
        catch (Microsoft.Xna.Framework.Content.ContentLoadException ex)
        {
            ModEntry.ModMonitor?.Log($"[Evening] The names of the festivals could not be read: {ex.Message}", LogLevel.Trace);
            return null;
        }
    }

    /// <summary>Whose birthday it is, and the cheapest of what they love most.</summary>
    private static List<(string Who, string? Gift)> Birthdays(WorldDate day, Farmer me)
    {
        var found = new List<(string, string?)>();
        string season = Utility.getSeasonKey(day.Season);
        Utility.ForEachVillager(who =>
        {
            if (who.Birthday_Day == day.DayOfMonth && string.Equals(who.Birthday_Season, season, StringComparison.OrdinalIgnoreCase) && who.CanSocialize && me.friendshipData.ContainsKey(who.Name) && who is not Child)
                found.Add((who.displayName, LovedBy(who)));
            return found.Count < 3;
        });
        return found;
    }

    private static string? LovedBy(NPC who)
    {
        if (!Game1.NPCGiftTastes.TryGetValue(who.Name, out string? raw) || raw.Split('/') is not { Length: > 1 } tastes)
            return null;
        Item? best = null;
        foreach (string id in tastes[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (id.StartsWith('-') || ItemRegistry.Create("(O)" + id, 1, 0, allowNull: true) is not { } item || who.getGiftTasteForThisItem(item) != NPC.gift_taste_love)
                continue;
            if (best == null || item.salePrice() < best.salePrice())
                best = item;
        }
        return best?.DisplayName;
    }

    /// <summary>How many of the watered plants of the farm will be ready to be picked tomorrow.</summary>
    internal static int RipeTomorrow()
    {
        int ripe = 0;
        foreach (TerrainFeature each in Game1.getFarm().terrainFeatures.Values)
        {
            if (each is not HoeDirt { crop: { } crop } soil || crop.dead.Value || crop.forageCrop.Value || soil.readyForHarvest() || !soil.isWatered())
                continue;
            int last = crop.phaseDays.Count - 1;
            if (crop.fullyGrown.Value ? crop.dayOfCurrentPhase.Value == 1 : crop.currentPhase.Value == last - 1 && crop.dayOfCurrentPhase.Value + 1 >= crop.phaseDays[last - 1])
                ripe++;
        }
        return ripe;
    }
}
