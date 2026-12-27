using System;
using System.Collections.Generic;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// A moment that can become a star. The wishes are asked for by the companion, one a day; the first times arrive by
/// themselves. <c>Needs</c> is how long it has to last, in milliseconds; none for what happens in an instant.
/// </summary>
internal sealed record SkyMoment(string Key, bool IsWish, string Picture, CloudMood Mood, double Needs, string Fans = "", string Never = "")
{
    /// <summary>What it is called: the wish as it is said, or the title of the first time.</summary>
    internal string Text => I18n.Get((IsWish ? "sky.wish." : "sky.first.") + Key);

    internal bool IsLovedBy(string who) => Lists(Fans, who);

    internal bool IsFor(string who) => !Lists(Never, who);

    private static bool Lists(string names, string who) => names.Length > 0 && (" " + names + " ").Contains(" " + who + " ", StringComparison.Ordinal);
}

/// <summary>All the moments, and the places and skies they need.</summary>
internal static class SkyKinds
{
    private static readonly SkyMoment[] All =
    {
        // places
        new("beach", true, "own:parasol", CloudMood.Sunny, 8000, "Elliott Haley Alex Willy Sam Vincent Leo Sandy"),
        new("forest", true, "own:tree", CloudMood.Breeze, 8000, "Leah Linus Jas Wizard Marnie Leo"),
        new("mountain", true, "own:peak", CloudMood.Breeze, 8000, "Linus Robin Demetrius Sebastian Maru Alex Dwarf"),
        new("saloon", true, "(O)206", CloudMood.Yummy, 9000, "Shane Pam Gus Emily Clint Leah Elliott Willy", "Jas Vincent Krobus Dwarf Wizard"),
        new("museum", true, "(O)102", CloudMood.Sleepy, 8000, "Penny Harvey Demetrius Maru Elliott Jas Vincent", "Krobus"),
        new("farm", true, "(O)276", CloudMood.Sunny, 10000, "Marnie Jas Shane Vincent Evelyn George Leo Jodi"),
        new("woods", true, "(O)257", CloudMood.Breeze, 8000, "Wizard Leah Linus Krobus Abigail"),
        new("island", true, "(O)88", CloudMood.Sunny, 8000, "Leo Willy Sandy Haley"),

        // the sky of that moment
        new("stars", true, "keep:star_chart", CloudMood.Night, 7000, "Maru Sebastian Abigail Harvey Wizard Penny Krobus Demetrius Leah"),
        new("sunset", true, "own:sunset", CloudMood.Love, 6000, "Elliott Haley Penny Harvey Evelyn Caroline Emily"),
        new("rain", true, "own:umbrella", CloudMood.Rain, 12000, "Sebastian Krobus Caroline Linus Abigail"),
        new("snow", true, "own:snowman", CloudMood.Snow, 12000, "Jas Vincent Sam Evelyn Robin Linus"),

        // doing something, or nothing at all
        new("water", true, "own:pond", CloudMood.Day, 7000, "Willy Linus Leah Elliott Sebastian Kent"),
        new("sit", true, "(F)0", CloudMood.Day, 6000, "George Evelyn Penny Harvey Pam Kent Lewis"),
        new("run", true, "(B)504", CloudMood.Sunny, 14000, "Alex Sam Vincent Abigail Jas Leo", "George Evelyn"),
        new("fire", true, "(BC)146", CloudMood.Night, 6000, "Linus Leah Sam Robin Kent Willy"),
        new("ride", true, "own:horse", CloudMood.Breeze, 10000, "Alex Jas Sandy Marnie", "George Evelyn"),
        new("flower", true, "(O)595", CloudMood.Love, 0, "Evelyn Caroline Haley Leah Emily Penny Sandy Jas"),
        new("gift", true, "cursors:229,410,14,14", CloudMood.Shiny, 0),
        new("fish", true, "(O)145", CloudMood.Rain, 0, "Willy Linus Elliott Sebastian Kent Leo"),
        new("pet", true, "own:chicken", CloudMood.Love, 0, "Marnie Shane Jas Haley Emily Leo Robin"),
        new("picnic", true, "keep:picnic_basket", CloudMood.Yummy, 0, "Jodi Penny Gus Evelyn Harvey"),
        new("mine", true, "(T)Pickaxe", CloudMood.Storm, 0, "Abigail Clint Dwarf Wizard Sebastian Krobus Maru", "Jas Vincent George Evelyn"),
        new("photo", true, "keep:camera", CloudMood.Shiny, 0, "Haley Emily Sam Alex"),
        new("eat", true, "(O)223", CloudMood.Yummy, 0, "Gus Shane Pam Sam Jodi Vincent Linus"),

        // the two dates of the season games
        new("dance", true, "own:couple", CloudMood.Music, 0, "Emily Haley Robin Demetrius Evelyn Sandy Elliott Penny Jodi Gus", "Jas Vincent Krobus Dwarf Wizard Leo"),
        new("boat", true, "own:boat", CloudMood.Shiny, 0, "Willy Elliott Leah Linus Penny Caroline Leo Maru Kent Harvey"),

        // whoever fears heights the most has a shelf full of little planes at home
        new("fly", true, "own:plane", CloudMood.Breeze, 0, "Harvey Abigail Sam Maru Emily Alex Haley Leo Sandy Vincent", "Krobus Dwarf George"),

        // the first times
        new("walk", false, "(B)504", CloudMood.Sunny, 60000),
        new("hand", false, "own:heart", CloudMood.Love, 9000),
        new("night", false, "own:moon", CloudMood.Night, 25000),
        new("couple", false, "(O)458", CloudMood.Love, 25000),
        new("wedding", false, "(O)460", CloudMood.Love, 25000),
        new("birthday", false, "(O)221", CloudMood.Shiny, 40000),
        new("camp", false, "(O)TentKit", CloudMood.Night, 15000),
        new("date", false, "(O)421", CloudMood.Love, 0),
        new("duo", false, "(W)4", CloudMood.Shiny, 0),
        new("play", false, "own:kite", CloudMood.Breeze, 0),
        new("wear", false, "own:shirt", CloudMood.Shiny, 0),
        new("flight", false, "own:plane", CloudMood.Breeze, 0),
        new("tendays", false, "keep:postcard", CloudMood.Shiny, 0),
        new("seasons", false, "(O)595", CloudMood.Shiny, 0)
    };

    private static readonly Dictionary<string, SkyMoment> ByKey = Index();

    private static Dictionary<string, SkyMoment> Index()
    {
        var index = new Dictionary<string, SkyMoment>(StringComparer.Ordinal);
        foreach (SkyMoment moment in All)
            index[moment.Key] = moment;
        return index;
    }

    internal static IReadOnlyList<SkyMoment> Every => All;

    internal static bool TryGet(string key, out SkyMoment moment) => ByKey.TryGetValue(key, out moment!);

    // ------------------------------------------------------------------ what can be asked for today
    /// <summary>Whether this wish could still come true today for these two.</summary>
    internal static bool CanComeTrue(SkyMoment wish, Farmer me, NPC who)
    {
        if (!wish.IsFor(who.Name))
            return false;
        int time = Game1.timeOfDay;
        GameLocation valley = Game1.getFarm();
        bool wet = Game1.isRaining || Game1.isLightning || Game1.isGreenRain;
        switch (wish.Key)
        {
            case "saloon": return time < 2230;
            case "museum": return time < 1630;
            case "farm": return !LivesHere(me, who);
            case "woods": return me.mailReceived.Contains("beenToWoods");
            case "island": return Game1.MasterPlayer.hasOrWillReceiveMail("Visited_Island") && time < 2100;
            case "stars": return !wet && time < 2330;
            case "sunset": return !wet && time < Game1.getStartingToGetDarkTime(valley);
            case "rain": return wet;
            case "snow": return Game1.season == Season.Winter;
            case "ride": return me.horseName.Value != null;
            case "gift": case "flower": return me.friendshipData.TryGetValue(who.Name, out Friendship? bond) && bond.GiftsToday == 0 && (bond.GiftsThisWeek < 2 || bond.IsMarried());
            case "fish": return me.stats.FishCaught > 0;
            case "pet": return valley.getAllFarmAnimals().Count > 0 || me.hasPet();
            case "picnic": return !wet && time < 1900;
            case "mine": return me.deepestMineLevel > 2;
            case "fire": return !wet || time < 2000;
            case "dance": return Config.TogetherOptions.Current.SeasonGames && time < 2200;
            case "boat": return Config.TogetherOptions.Current.SeasonGames && !wet && time < 2300;
            case "fly": return Air.Flight.FlightHost.Enabled && Air.Craft.Fleet.Current(me) != null && !Game1.isLightning && time < 2200;
            default: return true;
        }
    }

    /// <summary>Whoever already lives on the farm does not wish to visit it.</summary>
    private static bool LivesHere(Farmer me, NPC who) =>
        who.Name.StartsWith("VB_Child_", StringComparison.Ordinal) || me.friendshipData.TryGetValue(who.Name, out Friendship? bond) && (bond.IsMarried() || bond.IsRoommate());

    // ------------------------------------------------------------------ whether it is happening
    /// <summary>What the two of them are doing right now.</summary>
    internal readonly record struct Doing(GameLocation Place, bool Still, bool Walking, bool Running, bool Riding, bool Sitting);

    /// <summary>Whether a wish that lasts a while is being lived at this very moment.</summary>
    internal static bool IsHappening(string wish, Farmer me, in Doing now)
    {
        GameLocation place = now.Place;
        switch (wish)
        {
            case "beach": return place is Beach || place is IslandLocation && place.IsOutdoors && place.Name is "IslandSouth" or "IslandWest" or "IslandSouthEast";
            case "forest": return place is Forest;
            case "mountain": return place is Mountain;
            case "saloon": return place.Name == "Saloon";
            case "museum": return place is LibraryMuseum;
            case "farm": return place.IsFarm || place is FarmHouse || place.IsGreenhouse;
            case "woods": return place is Woods;
            case "island": return place is IslandLocation;
            case "stars": return now.Still && place.IsOutdoors && Game1.isDarkOut(place) && !LocationClimateHelper.IsRainingEffectively(place);
            case "sunset": return now.Still && place.IsOutdoors && Game1.isStartingToGetDarkOut(place) && !Game1.isDarkOut(place) && !LocationClimateHelper.IsRainingEffectively(place);
            case "rain": return now.Walking && LocationClimateHelper.IsRainingEffectively(place);
            case "snow": return now.Walking && LocationClimateHelper.IsColdOrWinterAllowed(place);
            case "water": return now.Still && place.IsOutdoors && IsWaterNear(place, me.TilePoint.X, me.TilePoint.Y);
            case "sit": return now.Sitting;
            case "run": return now.Running;
            case "ride": return now.Riding && now.Walking;
            case "fire": return now.Still && IsFireNear(place, me);
            default: return false;
        }
    }

    private static bool IsWaterNear(GameLocation place, int x, int y)
    {
        for (int dy = -3; dy <= 3; dy++)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                if (place.isWaterTile(x + dx, y + dy))
                    return true;
            }
        }
        return false;
    }

    /// <summary>A campfire or a lit fireplace a few steps away.</summary>
    private static bool IsFireNear(GameLocation place, Farmer me)
    {
        for (int dy = -4; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                if (place.objects.TryGetValue(new Microsoft.Xna.Framework.Vector2(me.TilePoint.X + dx, me.TilePoint.Y + dy), out StardewValley.Object? thing) && thing.IsOn && thing.QualifiedItemId is "(BC)146" or "(BC)278")
                    return true;
            }
        }
        foreach (StardewValley.Objects.Furniture furniture in place.furniture)
        {
            if (furniture.furniture_type.Value == StardewValley.Objects.Furniture.fireplace && furniture.IsOn && Microsoft.Xna.Framework.Vector2.Distance(furniture.TileLocation, me.Tile) < 5.5f)
                return true;
        }
        return false;
    }
}
