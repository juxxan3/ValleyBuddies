using System;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// The name on a hand-made piece and the price on its tag. The maker may ask more or less than the usual price when
/// a child takes the piece on a trip: a dear piece sells less often, a cheap one always finds a buyer.
/// </summary>
public static class CraftTags
{
    /// <summary>The price the maker wrote on the tag. It lives on the piece itself.</summary>
    public const string AskKey = "juxxan.valleybuddies/CraftAsk";

    /// <summary>A masterpiece is worth this many times an ordinary piece.</summary>
    public const double MasterFactor = 2.5;

    /// <summary>What each quality is worth, in times an ordinary piece: ordinary, silver, gold, masterpiece.</summary>
    public static double QualityFactor(int quality) => quality switch
    {
        CraftDesign.MasterQuality => MasterFactor,
        CraftDesign.GoldQuality => 1.5,
        CraftDesign.SilverQuality => 1.25,
        _ => 1,
    };

    private const double LowFactor = .5, HighFactor = 3;

    /// <summary>
    /// The usual travel price of each trade, decided on this computer. Hand-made work is dear: it is trade for
    /// late-game players, who already have gold to spend and to earn (the user's decision, 20/12/2026).
    /// </summary>
    public static int Base(char letter) => letter switch
    {
        'S' => 50_000,
        'P' => 50_000,
        'H' => 50_000,
        'B' => 50_000,
        'C' => 50_000,
        'K' => 50_000,
        'T' => 60_000,
        'V' => 60_000,
        'G' => 80_000,
        'R' => 90_000,
        _ => 50_000,
    };

    public static int BaseOf(ICraftTrade trade, CraftDesign design) => (int)(Base(trade.IdLetter) * QualityFactor(design.Quality));

    public static int Lowest(int usual) => Math.Max(100, (int)(usual * LowFactor) / 100 * 100);

    public static int Highest(int usual) => (int)(usual * HighFactor) / 100 * 100;

    /// <summary>One press of the price buttons: a twentieth of the usual price, in round hundreds.</summary>
    public static int Step(int usual) => Math.Max(100, usual / 20 / 100 * 100);

    /// <summary>A price that came from anywhere (a piece, a save, the network), brought inside the allowed range. 0 or less means the usual price.</summary>
    public static int Clamp(int ask, int usual) => ask <= 0 ? usual : Math.Clamp(ask, Lowest(usual), Highest(usual));

    /// <summary>The price on the tag of a piece, or 0 if the maker left the usual one.</summary>
    public static int Read(Item piece)
        => piece.modData.TryGetValue(AskKey, out string? text) && int.TryParse(text, out int ask) && ask > 0 ? ask : 0;

    public static void Write(Item piece, int ask, int usual)
    {
        if (ask <= 0 || ask == usual)
            piece.modData.Remove(AskKey);
        else
            piece.modData[AskKey] = Clamp(ask, usual).ToString();
    }

    /// <summary>How likely a made-up farm is to buy at this price: always at the usual price or less, one time in five at the highest.</summary>
    public static double SellOdds(int ask, int usual) => ask <= usual ? 1 : Math.Clamp(1 - (ask / (double)Math.Max(1, usual) - 1) * .4, .2, 1);

    /// <summary>How often a made-up farm has a customer for a piece of each quality sold at its usual price.</summary>
    public static double Demand(int quality) => quality switch
    {
        CraftDesign.MasterQuality => .9,
        CraftDesign.GoldQuality => .7,
        CraftDesign.SilverQuality => .5,
        _ => .35,
    };

    /// <summary>
    /// The real odds that a made-up farm buys a piece: the demand for its quality, less if the tag is dear (as the tag
    /// showed its maker) and somewhat more if it is cheap (up to half as much again at half price). Never a sure thing.
    /// </summary>
    public static double BuyerOdds(int ask, int usual, int quality)
    {
        double ratio = ask / (double)Math.Max(1, usual);
        double price = ratio > 1 ? SellOdds(ask, usual) : 1 + (1 - ratio);
        return Math.Clamp(Demand(quality) * price, .05, .95);
    }

    /// <summary>The words that tell the maker how a price will do: 0 easy, 1 fair, 2 hard.</summary>
    public static int Mood(int ask, int usual, int quality)
    {
        double odds = BuyerOdds(ask, usual, quality);
        return odds >= .6 ? 0 : odds >= .3 ? 1 : 2;
    }

    /// <summary>The name of a piece: who made it, and whether it is a masterpiece.</summary>
    public static string Name(string tradeKey, CraftRecord record, CraftDesign design)
    {
        string name = string.IsNullOrEmpty(record.Maker) ? I18n.Get($"crafts.{tradeKey}.name_plain") : I18n.Get($"crafts.{tradeKey}.name", new { maker = record.Maker });
        return design.Quality switch
        {
            CraftDesign.MasterQuality => I18n.Get("crafts.master.name", new { name }),
            CraftDesign.GoldQuality => I18n.Get("crafts.quality.gold.name", new { name }),
            CraftDesign.SilverQuality => I18n.Get("crafts.quality.silver.name", new { name }),
            _ => name,
        };
    }

    public static string Description(CraftRecord record, CraftDesign design, string signedKey = "crafts.signed_any", string unsignedKey = "crafts.unsigned_any")
    {
        string text = string.IsNullOrEmpty(record.Maker) ? I18n.Get(unsignedKey) : I18n.Get(signedKey, new { maker = record.Maker, farm = record.Farm });
        return design.Master ? text + " " + I18n.Get("crafts.master.desc") : text;
    }

    /// <summary>The shop price written in the game data.</summary>
    public static int DataPrice(int usual, CraftDesign design) => (int)(usual * QualityFactor(design.Quality));
}
