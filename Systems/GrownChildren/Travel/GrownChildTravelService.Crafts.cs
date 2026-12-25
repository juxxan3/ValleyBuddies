using System;
using System.Linq;
using StardewValley;
using ValleyBuddies.Systems.Crafts;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Hand-made pieces in the backpack. A piece never travels as an image: only its short design code, the trade letter
/// inside its id and the signature. The computer that receives it decodes the code strictly, checks that the id is the
/// fingerprint of that very code and paints the piece again by itself. Anything else is left out.
/// </summary>
public sealed partial class GrownChildTravelService
{
    /// <summary>All design codes of one backpack together, so the whole request stays small.</summary>
    public const int MaxCraftCodeChars = 2400;
    private const int WireIdLength = 20; // "VBC" + trade letter + 16 hex
    /// <summary>Room for the goods inside the 4 KB message, leaving space for names, the letter and the child's looks.</summary>
    private const int MaxGoodsWireBytes = 3300;

    /// <summary>Roughly what one kind of goods weighs in the message that goes to the server.</summary>
    private static int WireCost(TravelGood good) => IsCraft(good)
        ? 100 + good.Code.Length + System.Text.Encoding.UTF8.GetByteCount(good.Maker ?? string.Empty) + System.Text.Encoding.UTF8.GetByteCount(good.Farm ?? string.Empty)
        : 34 + good.Id.Length;

    private static CraftRegistry? CraftBook => CraftsModule.Registry;

    private static bool IsCraft(TravelGood good) => !string.IsNullOrEmpty(good.Code);

    /// <summary>A signed piece of a known trade, as it left the painting table.</summary>
    private static bool IsCraftPiece(Item? item)
    {
        return item != null
            && item.Stack == 1
            && !CraftRegistry.IsLive(item.ItemId)
            && CraftBook?.TryRead(item.ItemId, out _, out _, out _) == true
            && item.modData.Keys.All(k => k.Contains("ValleyBuddies", StringComparison.OrdinalIgnoreCase));
    }

    private static TravelGood CraftToGood(Item item)
    {
        CraftBook!.TryRead(item.ItemId, out ICraftTrade trade, out CraftDesign design, out CraftRecord record);
        int usual = CraftTags.BaseOf(trade, design);
        int ask = CraftTags.Read(item);
        return new TravelGood
        {
            Id = item.ItemId, Count = Math.Max(1, item.Stack), Code = record.Code, Maker = record.Maker, Farm = record.Farm,
            Ask = ask > 0 && CraftTags.Clamp(ask, usual) != usual ? CraftTags.Clamp(ask, usual) : 0
        };
    }

    private static TravelGood CopyGood(TravelGood good, int count)
        => new() { Id = good.Id, Count = count, Quality = good.Quality, Code = good.Code, Maker = good.Maker, Farm = good.Farm, Ask = good.Ask };

    /// <summary>The usual price of a piece: its trade, and more if it is a masterpiece. Read from the design, never from the network.</summary>
    private static int CraftUsualPrice(TravelGood good)
    {
        if (CraftBook == null || good.Id.Length < CraftRegistry.IdPrefix.Length + 1)
            return 0;
        char letter = good.Id[CraftRegistry.IdPrefix.Length];
        foreach (ICraftTrade trade in CraftBook.Trades)
        {
            if (trade.IdLetter == letter && CraftDesign.TryDecode(good.Code, trade.MoldCount, trade.Width, trade.Height, out CraftDesign design))
                return CraftTags.BaseOf(trade, design);
        }

        return CraftTags.Base(letter);
    }

    /// <summary>The quality written in the design of a piece: 0 ordinary, 1 silver, 2 gold, 3 masterpiece.</summary>
    private static int CraftQuality(TravelGood good)
    {
        if (CraftBook == null || good.Id.Length < CraftRegistry.IdPrefix.Length + 1)
            return 0;
        char letter = good.Id[CraftRegistry.IdPrefix.Length];
        foreach (ICraftTrade trade in CraftBook.Trades)
        {
            if (trade.IdLetter == letter && CraftDesign.TryDecode(good.Code, trade.MoldCount, trade.Width, trade.Height, out CraftDesign design))
                return design.Quality;
        }

        return 0;
    }

    /// <summary>
    /// How likely a made-up farm is to buy one kind of goods. Ordinary goods always find a buyer; a hand-made piece is a
    /// luxury, so it needs a customer for it: better work and a kinder price find one more often.
    /// </summary>
    private static double SellOdds(TravelGood good)
    {
        if (!IsCraft(good))
            return 1;
        int usual = CraftUsualPrice(good);
        return CraftTags.BuyerOdds(good.Ask > 0 ? good.Ask : usual, usual, CraftQuality(good));
    }

    /// <summary>The id as it travels: letters and digits only.</summary>
    private static string WireId(TravelGood good) => IsCraft(good) ? good.Id.Replace(".", string.Empty) : good.Id;

    /// <summary>The price of a piece: the maker's tag if it has one (kept inside the allowed range), else the usual price of its trade.</summary>
    private static int CraftUnitPrice(TravelGood good)
    {
        int usual = CraftUsualPrice(good);
        return usual <= 0 ? 0 : CraftTags.Clamp(good.Ask, usual);
    }

    private static Item? CreateCraft(TravelGood good)
    {
        var book = CraftBook;
        if (book == null)
            return null;
        if (book.Ensure(good.Id, good.Code, good.Maker, good.Farm))
            book.Share(good.Id);
        if (!book.TryRead(good.Id, out ICraftTrade trade, out _, out _))
            return null;
        Item? piece = ItemRegistry.Create(trade.Qualifier + good.Id, 1, 0, allowNull: true);
        if (piece != null)
        {
            book.Stamp(piece);
            // A piece that comes home unsold keeps its tag
            if (good.Ask > 0)
                CraftTags.Write(piece, good.Ask, CraftUsualPrice(good));
        }

        return piece;
    }

    /// <summary>
    /// A piece that came from the network. It is accepted only when the code is an exact design of the trade named in the
    /// id and the id is the fingerprint of that code. Null for anything else.
    /// </summary>
    /// <summary>The price tag of a piece in a message from the network: a whole number, or 0 when it is missing or is anything else.</summary>
    private static int ReadAsk(System.Text.Json.Nodes.JsonNode? good)
    {
        try
        {
            return (int?)good?["ask"] ?? 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            // Not a number: the piece is still good, it just has no tag
            return 0;
        }
    }

    private static TravelGood? ReadCraft(string wireId, string? code, string? maker, string? farm, int ask = 0)
    {
        var book = CraftBook;
        if (book == null || string.IsNullOrEmpty(code) || code.Length > MaxCraftCodeChars || wireId.Length != WireIdLength
            || !wireId.StartsWith("VBC", StringComparison.Ordinal))
        {
            return null;
        }

        foreach (ICraftTrade trade in book.Trades)
        {
            if (trade.IdLetter != wireId[3] || !CraftDesign.TryDecode(code, trade.MoldCount, trade.Width, trade.Height, out _))
                continue;
            string id = CraftRegistry.MakeId(trade, code);
            if (id.Replace(".", string.Empty) == wireId)
            {
                var good = new TravelGood { Id = id, Count = 1, Code = code, Maker = CraftRecord.Clean(maker), Farm = CraftRecord.Clean(farm) };
                // The tag came from the network: it is brought inside the range this computer allows for such a piece
                int usual = CraftUsualPrice(good);
                good.Ask = ask > 0 && CraftTags.Clamp(ask, usual) != usual ? CraftTags.Clamp(ask, usual) : 0;
                return good;
            }
        }
        return null;
    }

    /// <summary>A plain shirt signed by the made-up farmer, for the local test visit.</summary>
    private static TravelGood? MakeTestCraft(string maker, string farm)
    {
        ICraftTrade? trade = CraftBook?.FindTrade("shirt");
        if (trade == null)
            return null;
        string code = CraftDesign.Blank(0, trade.Width, trade.Height).Encode();
        return new TravelGood { Id = CraftRegistry.MakeId(trade, code), Count = 1, Code = code, Maker = maker, Farm = farm };
    }
}
