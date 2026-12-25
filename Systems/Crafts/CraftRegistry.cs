using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// Knows every hand-made design on this machine and turns each one into game data and pixels on request.
/// Each piece carries its own design and signature in its mod data, so one that arrives from anywhere
/// (a trip, another player, an old save) is registered on sight.
/// </summary>
public sealed class CraftRegistry
{
    public const string IdPrefix = "VBC.";
    public const string CodeKey = "juxxan.valleybuddies/CraftCode";
    public const string MakerKey = "juxxan.valleybuddies/CraftMaker";
    public const string FarmKey = "juxxan.valleybuddies/CraftFarm";
    private const string GlobalDataKey = "crafts-designs";
    private const string TexturePrefix = "Mods/juxxan.valleybuddies/Craft/";

    private readonly IModHelper _helper;
    private readonly IMonitor _monitor;
    private readonly Dictionary<char, ICraftTrade> _trades = new();
    private Dictionary<string, CraftRecord> _known = new();

    public CraftRegistry(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public IEnumerable<ICraftTrade> Trades => _trades.Values;

    public int Count => _known.Count;

    /// <summary>The designs of one trade that are known on this machine, the last ones first.</summary>
    public IEnumerable<CraftRecord> DesignsOf(ICraftTrade trade)
        => _known.Where(known => known.Key.Length > IdPrefix.Length && known.Key[IdPrefix.Length] == trade.IdLetter).Select(known => known.Value).Reverse();

    public void AddTrade(ICraftTrade trade) => _trades[trade.IdLetter] = trade;

    public ICraftTrade? FindTrade(string key) => _trades.Values.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the designs known on this machine. Done at launch, so saved pieces find their data while the save loads.</summary>
    public void Load()
    {
        try
        {
            _known = _helper.Data.ReadGlobalData<Dictionary<string, CraftRecord>>(GlobalDataKey) ?? new Dictionary<string, CraftRecord>();
        }
        catch (Exception ex)
        {
            _monitor.Log($"[Crafts] Could not read the design book; starting an empty one. {ex.Message}", LogLevel.Warn);
            _known = new Dictionary<string, CraftRecord>();
        }
    }

    // ── The piece on the table ────────────────────────────────────────────────────────────
    // While a table is open, the design being painted exists as a real item of its own ("live"), so the game itself
    // can dress the doll with it. It is never saved, never signed and never given to anyone.

    private const string LiveSuffix = "live";
    private static readonly CraftRecord LiveRecord = new();
    private readonly Dictionary<string, CraftDesign> _live = new();

    public static string LiveId(ICraftTrade trade) => $"{IdPrefix}{trade.IdLetter}.{LiveSuffix}";

    public static bool IsLive(string? itemId) => itemId != null && itemId.EndsWith("." + LiveSuffix, StringComparison.Ordinal);

    /// <summary>Puts a design on the table (or changes it). Returns the id of its live item.</summary>
    public string SetLive(ICraftTrade trade, CraftDesign design)
    {
        string id = LiveId(trade);
        bool isNew = !_live.ContainsKey(id);
        _live[id] = design;
        if (isNew)
        {
            _helper.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.IsEquivalentTo(trade.DataAsset));
            _helper.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.StartsWith(TexturePrefix + id));
        }
        else
        {
            // Same size every time: the pixels are written over the texture the game already holds
            Paint(TexturePrefix + id, trade.BuildPixels(design, out _, out _));
            if (trade is ICraftSecondTexture extra)
                Paint(TexturePrefix + id + CraftArt.SecondSuffix, extra.BuildSecond(design, out _, out _));
        }

        return id;
    }

    /// <summary>
    /// Every body keeps its own copy of the colors of its shoes, so painting the one of the game is not enough: the copy of
    /// this body is painted too.
    /// </summary>
    internal void RepaintShoes(Farmer body, ICraftTrade trade, CraftDesign design)
    {
        if (trade is not ICraftSecondTexture extra)
            return;
        try
        {
            Color[] tones = extra.BuildSecond(design, out _, out _);
            Texture2D own = _helper.Reflection.GetField<LocalizedContentManager>(body.FarmerRenderer, "farmerTextureManager").GetValue()
                .Load<Texture2D>(TexturePrefix + LiveId(trade) + CraftArt.SecondSuffix);
            if (own.Width * own.Height == tones.Length)
                own.SetData(tones);
        }
        catch (Exception ex)
        {
            _monitor.LogOnce($"[Crafts] The shoes of the doll could not be repainted: {ex.Message}", LogLevel.Trace);
        }
    }

    public void ClearLive(ICraftTrade trade) => _live.Remove(LiveId(trade));

    private void Paint(string asset, Color[] pixels)
    {
        try
        {
            Texture2D texture = Game1.content.Load<Texture2D>(asset);
            if (texture.Width * texture.Height == pixels.Length)
                texture.SetData(pixels);
        }
        catch (Exception ex)
        {
            _monitor.LogOnce($"[Crafts] Could not repaint the piece on the table ({asset}): {ex.Message}", LogLevel.Trace);
        }
    }

    public static string MakeId(ICraftTrade trade, string code) => $"{IdPrefix}{trade.IdLetter}.{CraftDesign.Fingerprint(code)}";

    /// <summary>The trade an item id belongs to. False for anything that is not one of ours.</summary>
    private bool TryTrade(string? itemId, out ICraftTrade trade)
    {
        trade = null!;
        return itemId != null && itemId.StartsWith(IdPrefix, StringComparison.Ordinal) && itemId.Length > IdPrefix.Length + 2
            && itemId[IdPrefix.Length + 1] == '.' && _trades.TryGetValue(itemId[IdPrefix.Length], out trade!);
    }

    /// <summary>The design behind a known item id.</summary>
    public bool TryRead(string? itemId, out ICraftTrade trade, out CraftDesign design, out CraftRecord record)
    {
        design = null!;
        record = null!;
        if (itemId != null && _live.TryGetValue(itemId, out CraftDesign? live) && TryTrade(itemId, out trade))
        {
            design = live;
            record = LiveRecord;
            return true;
        }

        return TryTrade(itemId, out trade) && _known.TryGetValue(itemId!, out record!)
            && CraftDesign.TryDecode(record.Code, trade.MoldCount, trade.Width, trade.Height, out design);
    }

    /// <summary>
    /// Makes sure a design has its game data. The code must be a real design of that trade and match the id.
    /// Returns true when it was new.
    /// </summary>
    public bool Ensure(string itemId, string? code, string? maker, string? farm)
    {
        if (code == null || _known.ContainsKey(itemId) || !TryTrade(itemId, out ICraftTrade trade)
            || !CraftDesign.TryDecode(code, trade.MoldCount, trade.Width, trade.Height, out _) || MakeId(trade, code) != itemId)
            return false;

        _known[itemId] = new CraftRecord { Code = code, Maker = CraftRecord.Clean(maker), Farm = CraftRecord.Clean(farm) };
        _helper.Data.WriteGlobalData(GlobalDataKey, _known);
        // Hats and boots have one data file per language: forget every one of them, not only the plain name.
        _helper.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.IsEquivalentTo(trade.DataAsset));
        return true;
    }

    /// <summary>Writes the design and the signature on the piece itself, so it can be read wherever it ends up.</summary>
    public void Stamp(Item piece)
    {
        if (_known.TryGetValue(piece.ItemId, out CraftRecord? record))
        {
            piece.modData[CodeKey] = record.Code;
            piece.modData[MakerKey] = record.Maker;
            piece.modData[FarmKey] = record.Farm;
        }
    }

    /// <summary>Registers every hand-made piece found in the world, and refreshes those that were unknown.</summary>
    public void ScanWorld()
    {
        if (!Context.IsWorldReady)
            return;

        var learned = new HashSet<string>();
        Utility.ForEachItem(item =>
        {
            if (TryTrade(item.ItemId, out _) && item.modData.TryGetValue(CodeKey, out string? code))
            {
                item.modData.TryGetValue(MakerKey, out string? maker);
                item.modData.TryGetValue(FarmKey, out string? farm);
                if (Ensure(item.ItemId, code, maker, farm))
                    learned.Add(item.ItemId);
            }

            return true;
        });

        if (learned.Count == 0)
            return;
        RefreshPieces(learned);
        _monitor.Log($"[Crafts] Learned {learned.Count} hand-made design(s) from pieces in this world.", LogLevel.Info);
    }

    /// <summary>Pieces that were here before their design was known are read again, and whoever wears them is drawn again.</summary>
    private void RefreshPieces(HashSet<string> ids)
    {
        Utility.ForEachItem(item =>
        {
            if (ids.Contains(item.ItemId) && TryTrade(item.ItemId, out ICraftTrade trade))
            {
                try
                {
                    trade.Refresh(item, _helper.Reflection);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[Crafts] Could not refresh {item.ItemId}: {ex.Message}", LogLevel.Warn);
                }
            }

            return true;
        });

        foreach (Farmer farmer in Game1.getOnlineFarmers())
            farmer.UpdateClothing();
    }

    // ── Several players ───────────────────────────────────────────────────────────────────
    // A design is a new item, and the game does not send item data: without word from its maker, the others would see an
    // unknown item (a red "no" sign for a hat, a white shirt) until the next morning.

    private const string DesignMessage = "CraftDesign";

    /// <summary>What travels to the other players: the design and who signed it.</summary>
    public sealed class SharedDesign
    {
        public string Id { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string Maker { get; set; } = string.Empty;
        public string Farm { get; set; } = string.Empty;
    }

    /// <summary>Tells the other players about a known design, so they see the piece as it is from the first moment.</summary>
    public void Share(string? itemId)
    {
        if (!Context.IsMultiplayer || itemId == null || !_known.TryGetValue(itemId, out CraftRecord? record))
            return;
        _helper.Multiplayer.SendMessage(
            new SharedDesign { Id = itemId, Code = record.Code, Maker = record.Maker, Farm = record.Farm },
            DesignMessage,
            modIDs: new[] { _helper.ModRegistry.ModID });
    }

    /// <summary>Someone who has just arrived shows what they bring: pieces made on other farms may be new to everybody here.</summary>
    public void ShareWhatIBring()
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer)
            return;
        Farmer me = Game1.player;
        IEnumerable<Item?> worn = new Item?[] { me.hat.Value, me.shirtItem.Value, me.pantsItem.Value, me.boots.Value, me.leftRing.Value, me.rightRing.Value };
        foreach (string id in me.Items.Concat(worn).Where(item => TryTrade(item?.ItemId, out _)).Select(item => item!.ItemId).Distinct())
            Share(id);
    }

    public void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
    {
        if (e.Type != DesignMessage || e.FromModID != _helper.ModRegistry.ModID)
            return;
        SharedDesign design = e.ReadAs<SharedDesign>();
        if (Ensure(design.Id, design.Code, design.Maker, design.Farm) && Context.IsWorldReady)
            RefreshPieces(new HashSet<string> { design.Id });
    }

    public void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        foreach (ICraftTrade trade in _trades.Values)
        {
            if (!e.NameWithoutLocale.IsEquivalentTo(trade.DataAsset))
                continue;

            e.Edit(asset =>
            {
                foreach (string itemId in _known.Keys.Concat(_live.Keys))
                {
                    if (TryRead(itemId, out ICraftTrade owner, out CraftDesign design, out CraftRecord record) && owner == trade)
                        trade.AddEntry(asset, itemId, TexturePrefix + itemId, design, record);
                }
            });
        }

        if (e.NameWithoutLocale.StartsWith(TexturePrefix))
        {
            // Asset names are not case-sensitive, ids are: find the id by comparing without case.
            string wanted = e.NameWithoutLocale.Name[TexturePrefix.Length..];
            var ids = _known.Keys.Concat(_live.Keys);
            string? itemId = ids.FirstOrDefault(k => string.Equals(k, wanted, StringComparison.OrdinalIgnoreCase));
            bool second = false;
            if (itemId == null && wanted.EndsWith(CraftArt.SecondSuffix, StringComparison.OrdinalIgnoreCase))
            {
                string first = wanted[..^CraftArt.SecondSuffix.Length];
                itemId = ids.FirstOrDefault(k => string.Equals(k, first, StringComparison.OrdinalIgnoreCase));
                second = true;
            }

            if (TryRead(itemId, out ICraftTrade maker, out CraftDesign found, out _))
            {
                if (!second)
                    e.LoadFrom(() => ToTexture(maker.BuildPixels(found, out int width, out int height), width, height), AssetLoadPriority.Exclusive);
                else if (maker is ICraftSecondTexture extra)
                    e.LoadFrom(() => ToTexture(extra.BuildSecond(found, out int width, out int height), width, height), AssetLoadPriority.Exclusive);
            }
        }
    }

    /// <summary>Pixels to texture, on the CPU.</summary>
    public static Texture2D ToTexture(Color[] pixels, int width, int height)
    {
        Texture2D texture = new(Game1.graphics.GraphicsDevice, width, height);
        texture.SetData(pixels);
        return texture;
    }
}
