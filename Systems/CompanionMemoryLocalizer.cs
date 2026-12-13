namespace ValleyBuddies.Systems;

using System;
using System.Text.RegularExpressions;
using StardewValley;
using ValleyBuddies.Utilities;

/// <summary>
/// Translates saved and newly recorded Companion Memory entries (including [Day N] prefixes)
/// into warm, natural localized journal text across all 11 supported languages.
/// </summary>
public static class CompanionMemoryLocalizer
{
    private static readonly Regex DayPrefixRegex = new(@"^\[Day\s+(\d+)\]\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StargazeQuoteRegex = new(@"^We had a heartfelt conversation together under the starry night sky on the farm:\s*""(.*)""$", RegexOptions.Compiled);
    private static readonly Regex CampQuoteRegex = new(@"^We shared an intimate starry night campout in the tent on the farm:\s*""(.*)""$", RegexOptions.Compiled);
    private static readonly Regex EnteredLocRegex = new(@"^We entered (.+?) together:\s*""(.*)""$", RegexOptions.Compiled);
    private static readonly Regex SurpriseGiftRegex = new(@"^I paid a surprise visit to the farm and gave the farmer a special gift I brought for them:\s*(.+?)\.$", RegexOptions.Compiled);
    private static readonly Regex ChopTreesGiveRegex = new(@"^I helped the farmer chop down (\d+) wild trees \((\d+) wood\) and gave them to the farmer\.$", RegexOptions.Compiled);
    private static readonly Regex ChopTreesChestRegex = new(@"^I helped the farmer chop down (\d+) wild trees on the farm \((\d+) wood\) and stored the wood in the outdoor chest\.$", RegexOptions.Compiled);
    private static readonly Regex ChopWoodGiveRegex = new(@"^I collected (\d+) pieces of firewood and branches and gave them to the farmer\.$", RegexOptions.Compiled);
    private static readonly Regex ChopWoodChestRegex = new(@"^I collected (\d+) pieces of firewood and branches on the farm and stored them in the chest\.$", RegexOptions.Compiled);
    private static readonly Regex ClearDebrisGiveRegex = new(@"^I helped clear debris and gave (\d+) materials to the farmer\.$", RegexOptions.Compiled);
    private static readonly Regex ClearDebrisChestRegex = new(@"^I helped clear debris and safely stored (\d+) materials in the chest\.$", RegexOptions.Compiled);
    private static readonly Regex FetchChestRegex = new(@"^I retrieved all the (.+?) \((\d+) items\) from the chest and handed them to the farmer\.$", RegexOptions.Compiled);
    private static readonly Regex HarvestGiveRegex = new(@"^I helped harvest (\d+) ripe crops and gave them to the farmer\.$", RegexOptions.Compiled);
    private static readonly Regex HarvestChestRegex = new(@"^I helped on the farm by harvesting (\d+) ripe crops and safely stored them in the chest\.$", RegexOptions.Compiled);
    private static readonly Regex MineGiveRegex = new(@"^I helped the farmer by mining (\d+) rocks/ores \((\d+) stone, (\d+) minerals\) and delivered them\.$", RegexOptions.Compiled);
    private static readonly Regex MineChestRegex = new(@"^I helped the farmer by mining (\d+) rocks/ores and stored (\d+) stone \+ (\d+) ores/gems in the chest\.$", RegexOptions.Compiled);
    private static readonly Regex CollectAnimalsRegex = new(@"^I tended the animals and stored (\d+) animal products safely in the chest\.$", RegexOptions.Compiled);
    private static readonly Regex PetAnimalsRegex = new(@"^I visited the farm animals and pets, giving love and petting (\d+) of them\.$", RegexOptions.Compiled);
    private static readonly Regex CoffeeBreakRegex = new(@"^We shared a relaxing coffee/tea break together on the farm, chatting and enjoying the peaceful atmosphere with (.+?)\.$", RegexOptions.Compiled);
    private static readonly Regex CinematicOutingRegex = new(@"^We shared a memorable moment together during our (.+?) outing\.$", RegexOptions.Compiled);
    private static readonly Regex OutingDestRegex = new(@"^We went on a wonderful outing together to (.+?)\.$", RegexOptions.Compiled);
    private static readonly Regex JealousySceneRegex = new(@"^We cleared up a jealous misunderstanding about (.+?) and made up warmly\.$", RegexOptions.Compiled);
    private static readonly Regex JealousyPoutRegex = new(@"^We laughed off a silly bout of jealousy about (.+?) and felt closer than ever\.$", RegexOptions.Compiled);

    public static string FormatMemoryLine(string? rawEntry)
    {
        if (string.IsNullOrWhiteSpace(rawEntry))
            return string.Empty;

        string trimmed = rawEntry.Trim();
        string prefix = string.Empty;
        string body = trimmed;

        Match dayMatch = DayPrefixRegex.Match(trimmed);
        if (dayMatch.Success)
        {
            string dayNum = dayMatch.Groups[1].Value;
            prefix = I18n.Get("journal.day_prefix", new { day = dayNum }) + " ";
            body = dayMatch.Groups[2].Value.Trim();
        }

        string localizedBody = TranslateMemoryBody(body);
        return prefix + localizedBody;
    }

    private static string TranslateMemoryBody(string body)
    {
        if (string.IsNullOrEmpty(body))
            return string.Empty;

        // Fast exact matches
        if (body.StartsWith("I spent the night sleeping over at the farmer's house.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.sleepover_morning");
        if (body.StartsWith("I spent the night camping out on the farm, woke up early", StringComparison.Ordinal))
            return I18n.Get("journal.mem.camp_morning");
        if (body.StartsWith("We set up a camping tent and lit a real warm campfire", StringComparison.Ordinal))
            return I18n.Get("journal.mem.camp_setup");
        if (body.StartsWith("I agreed to sleep over at the farmer's house for the night.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.sleepover_agree");
        if (body.StartsWith("We shared an intimate starry night campout in the tent on the farm, stargazing", StringComparison.Ordinal))
            return I18n.Get("journal.mem.camp_intimate");
        if (body.Equals("I had a wonderful time hanging out with the farmer today, and then headed back home.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.hangout_home");
        if (body.StartsWith("We skipped stones across the ocean waves at the beach", StringComparison.Ordinal))
            return I18n.Get("journal.mem.beach_pebbles");
        if (body.StartsWith("We stood together in the misty Secret Woods under the moonlight", StringComparison.Ordinal))
            return I18n.Get("journal.mem.secret_woods");
        if (body.StartsWith("The farmer paid me 100g to help with chores on the farm", StringComparison.Ordinal))
            return I18n.Get("journal.mem.hired_chores");
        if (body.Equals("I happily helped my friend the farmer with chores on the farm today.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.friend_chores");
        if (body.Equals("I returned to my daily routine at the farm after spending time with my spouse.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_routine");
        if (body.StartsWith("We took a peaceful stroll admiring the beautiful flowers", StringComparison.Ordinal))
            return I18n.Get("journal.mem.admire_farm");
        if (body.StartsWith("We shared a lovely picnic together sitting on the checkered blanket", StringComparison.Ordinal))
            return I18n.Get("journal.mem.picnic");
        if (body.StartsWith("We shared a late-night cup of warm coffee past midnight", StringComparison.Ordinal))
            return I18n.Get("journal.mem.late_coffee");
        if (body.StartsWith("We posed close together and took a commemorative photo", StringComparison.Ordinal))
            return I18n.Get("journal.mem.photo");
        if (body.Equals("We shared a slow, cozy morning over warm coffee together at home.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_lazy_morning");
        if (body.Equals("We laughed and cooked a homemade meal together in our kitchen.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_cooking_together");
        if (body.Equals("We spent a quiet, cozy evening indoors listening to the weather outside.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_rainy_evening");
        if (body.Equals("We stood out by the porch together watching the stars and fireflies over the farm.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_porch_stars");
        if (body.Equals("We smiled and reminisced together about the day we began our life on the farm.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_wedding_memory");
        if (body.Equals("We talked warmly about our hopes and plans together for the coming season.", StringComparison.Ordinal))
            return I18n.Get("journal.mem.spouse_season_dreams");

        // Parameterized templates
        Match m;
        if ((m = CoffeeBreakRegex.Match(body)).Success)
            return I18n.Get("journal.mem.coffee_break");
        if ((m = JealousySceneRegex.Match(body)).Success)
            return I18n.Get("journal.mem.jealousy_reconciled_scene", new { otherNpc = m.Groups[1].Value });
        if ((m = JealousyPoutRegex.Match(body)).Success)
            return I18n.Get("journal.mem.jealousy_reconciled_pout", new { otherNpc = m.Groups[1].Value });
        if ((m = StargazeQuoteRegex.Match(body)).Success)
            return I18n.Get("journal.mem.stargaze_quote", new { quote = m.Groups[1].Value });
        if ((m = CampQuoteRegex.Match(body)).Success)
            return I18n.Get("journal.mem.camp_intimate_quote", new { quote = m.Groups[1].Value });
        if ((m = EnteredLocRegex.Match(body)).Success)
            return I18n.Get("journal.mem.entered_loc", new { location = LocalizePlaceName(m.Groups[1].Value), quote = m.Groups[2].Value });
        if ((m = SurpriseGiftRegex.Match(body)).Success)
            return I18n.Get("journal.mem.surprise_visit_gift", new { item = m.Groups[1].Value });
        if ((m = ChopTreesGiveRegex.Match(body)).Success)
            return I18n.Get("journal.mem.chop_trees_give", new { count = m.Groups[1].Value, wood = m.Groups[2].Value });
        if ((m = ChopTreesChestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.chop_trees_chest", new { count = m.Groups[1].Value, wood = m.Groups[2].Value });
        if ((m = ChopWoodGiveRegex.Match(body)).Success)
            return I18n.Get("journal.mem.chop_wood_give", new { count = m.Groups[1].Value });
        if ((m = ChopWoodChestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.chop_wood_chest", new { count = m.Groups[1].Value });
        if ((m = ClearDebrisGiveRegex.Match(body)).Success)
            return I18n.Get("journal.mem.clear_debris_give", new { count = m.Groups[1].Value });
        if ((m = ClearDebrisChestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.clear_debris_chest", new { count = m.Groups[1].Value });
        if ((m = FetchChestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.fetch_chest", new { item = m.Groups[1].Value, count = m.Groups[2].Value });
        if ((m = HarvestGiveRegex.Match(body)).Success)
            return I18n.Get("journal.mem.harvest_give", new { count = m.Groups[1].Value });
        if ((m = HarvestChestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.harvest_chest", new { count = m.Groups[1].Value });
        if ((m = MineGiveRegex.Match(body)).Success)
            return I18n.Get("journal.mem.mine_give", new { count = m.Groups[1].Value, stone = m.Groups[2].Value, ores = m.Groups[3].Value });
        if ((m = MineChestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.mine_chest", new { count = m.Groups[1].Value, stone = m.Groups[2].Value, ores = m.Groups[3].Value });
        if ((m = CollectAnimalsRegex.Match(body)).Success)
            return I18n.Get("journal.mem.collect_animals", new { count = m.Groups[1].Value });
        if ((m = PetAnimalsRegex.Match(body)).Success)
            return I18n.Get("journal.mem.pet_animals", new { count = m.Groups[1].Value });
        if ((m = CinematicOutingRegex.Match(body)).Success)
            return I18n.Get("journal.mem.cinematic_outing", new { place = LocalizePlaceName(m.Groups[1].Value) });
        if ((m = OutingDestRegex.Match(body)).Success)
            return I18n.Get("journal.mem.outing_dest", new { place = LocalizePlaceName(m.Groups[1].Value) });

        return body;
    }

    private static string LocalizePlaceName(string rawPlace)
    {
        if (string.IsNullOrWhiteSpace(rawPlace))
            return rawPlace;

        string key = rawPlace.Trim().ToLowerInvariant() switch
        {
            "beach" => "outing.loc.beach",
            "forest" => "outing.loc.forest",
            "mountain" => "outing.loc.mountain",
            "saloon" => "outing.loc.saloon",
            "archaeologyhouse" or "museum" => "outing.loc.museum",
            "woods" or "secret_woods" => "outing.loc.secret_woods",
            "bathhouse_entry" or "bathhouse" or "spa" => "outing.loc.spa",
            "islandsouth" or "island" => "outing.loc.island",
            "town" => "outing.loc.town",
            "desert" => "outing.loc.desert",
            "railroad" => "outing.loc.railroad",
            "sewer" => "outing.loc.sewer",
            "farm" => "outing.loc.farm",
            "greenhouse" => "outing.loc.greenhouse",
            "mines" or "mine" => "outing.loc.mines",
            "sunset_golden" => "outing.loc.sunset_golden",
            "night_stars" => "outing.loc.night_stars",
            "rainy_shelter" => "outing.loc.rainy_shelter",
            "scenic" => "outing.loc.scenic",
            "home" => "outing.loc.home",
            _ => string.Empty
        };

        if (!string.IsNullOrEmpty(key))
            return I18n.Get(key);

        var loc = Game1.getLocationFromName(rawPlace.Trim());
        if (loc != null && !string.IsNullOrWhiteSpace(loc.DisplayName))
            return loc.DisplayName;

        return rawPlace;
    }
}
