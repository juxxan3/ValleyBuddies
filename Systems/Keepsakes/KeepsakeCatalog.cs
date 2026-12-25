using System;
using System.Collections.Generic;
using StardewValley;
using StardewValley.GameData.Buffs;
using StardewValley.GameData.Objects;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Keepsakes;

/// <summary>What a thing of the satchel is for.</summary>
public enum KeepsakeKind
{
    /// <summary>A small gift a companion gives after a day together. Twelve of them fill the memory tin.</summary>
    Keepsake,
    /// <summary>Something to eat that a companion shares on the way. It gives a real, modest bonus.</summary>
    Treat,
    /// <summary>The whistle and the memory tin.</summary>
    Tool,
    /// <summary>A thing to hold and use next to a companion to start an activity together.</summary>
    Kit,
    /// <summary>The prize for filling the tin.</summary>
    Prize,
}

/// <summary>One thing of the satchel. <see cref="Sprite"/> is its place in the sheet drawn by <c>keepsakes_art.py</c>.</summary>
public sealed record KeepsakeEntry(string Key, KeepsakeKind Kind, int Sprite, int Price, int ShopPrice = 0, JobKind? Starts = null)
{
    public string ItemId => KeepsakeCatalog.IdPrefix + Key;
    public string QualifiedId => "(O)" + ItemId;
}

/// <summary>
/// The companion's satchel: every object this part of the mod adds, in the order of the sheet.
/// No patches: entries in Data/Objects, a few lines in one shop and one picture loaded from the mod's folder.
/// </summary>
public static class KeepsakeCatalog
{
    public const string IdPrefix = "juxxan.valleybuddies_Keep_";
    public const string TextureName = "Mods/juxxan.valleybuddies/Keepsakes";
    public const string TextureFile = "assets/keepsakes/keepsakes.png";
    public const string ShopId = "SeedShop";

    /// <summary>Same order as <c>ORDER</c> in <c>04_Scripts_y_Docs/keepsakes_art.py</c>.</summary>
    public static readonly KeepsakeEntry[] All =
    {
        new("bracelet", KeepsakeKind.Keepsake, 0, 40),
        new("pressed_flower", KeepsakeKind.Keepsake, 1, 40),
        new("river_stone", KeepsakeKind.Keepsake, 2, 40),
        new("shell_necklace", KeepsakeKind.Keepsake, 3, 40),
        new("clover_charm", KeepsakeKind.Keepsake, 4, 40),
        new("crystal_chip", KeepsakeKind.Keepsake, 5, 40),
        new("hand_map", KeepsakeKind.Keepsake, 6, 40),
        new("feather", KeepsakeKind.Keepsake, 7, 40),
        new("cap_medal", KeepsakeKind.Keepsake, 8, 40),
        new("firefly_jar", KeepsakeKind.Keepsake, 9, 40),
        new("pine_cone", KeepsakeKind.Keepsake, 10, 40),
        new("postcard", KeepsakeKind.Keepsake, 11, 40),
        new("trail_mix", KeepsakeKind.Treat, 12, 60),
        new("cocoa_flask", KeepsakeKind.Treat, 13, 60),
        new("marshmallow", KeepsakeKind.Treat, 14, 60),
        new("whistle", KeepsakeKind.Tool, 15, 50, ShopPrice: 300),
        new("memory_tin", KeepsakeKind.Tool, 16, 50, ShopPrice: 200),
        new("picnic_basket", KeepsakeKind.Kit, 17, 100, ShopPrice: 800, Starts: JobKind.Picnic),
        new("songbook", KeepsakeKind.Kit, 18, 100, ShopPrice: 600, Starts: JobKind.PlayMusic),
        new("dance_ribbon", KeepsakeKind.Kit, 19, 100, ShopPrice: 500, Starts: JobKind.DanceTogether),
        new("star_chart", KeepsakeKind.Kit, 20, 100, ShopPrice: 700, Starts: JobKind.Stargaze),
        new("camera", KeepsakeKind.Kit, 21, 150, ShopPrice: 1200, Starts: JobKind.TakePhoto),
        new("golden_medal", KeepsakeKind.Prize, 22, 500),
    };

    private static readonly Dictionary<string, KeepsakeEntry> ByItemId = BuildIndex();

    public static KeepsakeEntry Whistle => Get("whistle");
    public static KeepsakeEntry Tin => Get("memory_tin");
    public static KeepsakeEntry Medal => Get("golden_medal");

    /// <summary>The twelve keepsakes of the tin, in the order they are shown.</summary>
    public static IEnumerable<KeepsakeEntry> Keepsakes()
    {
        foreach (KeepsakeEntry entry in All)
        {
            if (entry.Kind == KeepsakeKind.Keepsake)
                yield return entry;
        }
    }

    public static KeepsakeEntry Get(string key)
    {
        foreach (KeepsakeEntry entry in All)
        {
            if (entry.Key == key)
                return entry;
        }

        throw new ArgumentException("Unknown keepsake: " + key, nameof(key));
    }

    /// <summary>The satchel thing behind an item, or null when the item is something else.</summary>
    public static KeepsakeEntry? Of(Item? item)
    {
        return item is SObject && item.ItemId != null && ByItemId.TryGetValue(item.ItemId, out KeepsakeEntry? entry) ? entry : null;
    }

    public static string NameOf(KeepsakeEntry entry) => I18n.Get($"keepsake.{entry.Key}.name");

    /// <summary>The entries for Data/Objects, written in the language of whoever asks.</summary>
    public static void AddObjects(IDictionary<string, ObjectData> data)
    {
        foreach (KeepsakeEntry entry in All)
        {
            var item = new ObjectData
            {
                Name = entry.ItemId,
                DisplayName = NameOf(entry),
                Description = I18n.Get($"keepsake.{entry.Key}.desc"),
                Type = entry.Kind == KeepsakeKind.Treat ? "Cooking" : "Basic",
                Category = entry.Kind == KeepsakeKind.Treat ? SObject.CookingCategory : 0,
                Price = entry.Price,
                Edibility = entry.Kind == KeepsakeKind.Treat ? 22 : -300,
                Texture = TextureName,
                SpriteIndex = entry.Sprite,
                ExcludeFromRandomSale = true,
                ExcludeFromFishingCollection = true,
                ExcludeFromShippingCollection = true,
            };
            if (entry.Kind == KeepsakeKind.Treat)
                item.Buffs = new List<ObjectBuffData> { new() { Id = "Treat", Duration = 180, CustomAttributes = TreatBonus(entry.Key) } };
            data[entry.ItemId] = item;
        }
    }

    /// <summary>A modest bonus, the size of a cheap dish of the game: a little speed, a little more breath, a little luck.</summary>
    private static BuffAttributesData TreatBonus(string key) => key switch
    {
        "trail_mix" => new BuffAttributesData { Speed = 1f },
        "cocoa_flask" => new BuffAttributesData { MaxStamina = 30f },
        _ => new BuffAttributesData { LuckLevel = 1f },
    };

    private static Dictionary<string, KeepsakeEntry> BuildIndex()
    {
        var index = new Dictionary<string, KeepsakeEntry>(StringComparer.Ordinal);
        foreach (KeepsakeEntry entry in All)
            index[entry.ItemId] = entry;
        return index;
    }
}
