using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>
/// What is kept of the family and can be hung on a wall: the drawings each child makes of their stories, and the first coin that
/// went into the till of their shop. Ordinary pictures for the house, and never sold.
/// </summary>
internal static class FamilyKeepsakes
{
    private const string Prefix = "juxxan3.ValleyBuddies_Family_", TextureName = "Mods/juxxan3.ValleyBuddies/FamilyWall";
    private const string WhoKey = "juxxan3.ValleyBuddies/madeBy", DayKey = "juxxan3.ValleyBuddies/madeOn";
    private const int InRow = 5;

    /// <summary>In the order of the sheet: the heroes of the stories, what they draw of their own life, the coin, and what comes from school. The album has a place of its own.</summary>
    private static readonly string[] Kinds = StoryShelf.Heroes.Concat(new[] { "mom", "dad", "home", "school", "storm", "grandpa", "coin", string.Empty, "friends", "essay", "diploma" }).ToArray();

    /// <summary>What is not a drawing has its own name and its own words.</summary>
    private static bool HasOwnWords(string kind) => kind is "coin" or "friends" or "essay" or "diploma";

    /// <summary>The family album is an object too: it goes on a table and opens with a click.</summary>
    private const string Album = Prefix + "album", GivenKey = "juxxan3.ValleyBuddies/hasAlbum";
    private const int AlbumSquare = 62;

    internal static void Initialize(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Furniture");
    }

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFromModFile<Texture2D>("assets/evening/family_wall.png", AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Furniture"))
        {
            e.Edit(static asset =>
            {
                IDictionary<string, string> data = asset.AsDictionary<string, string>().Data;
                for (int i = 0; i < Kinds.Length; i++)
                {
                    if (Kinds[i].Length == 0)
                        continue;
                    string name = I18n.Get(HasOwnWords(Kinds[i]) ? "child.keep." + Kinds[i] : "child.keep.drawing", new { what = I18n.Get("child.keep." + Kinds[i]) }).Replace('/', ' ');
                    // a picture of two by two; the number is that of its first square of 16 in the sheet
                    data[Prefix + Kinds[i]] = $"Family {Kinds[i]}/painting/2 2/2 2/1/0/2/{name}/{i / InRow * InRow * 4 + i % InRow * 2}/{TextureName.Replace('/', '\\')}/true";
                }
                data[Album] = $"Family Album/decor/1 1/1 1/1/0/-1/{I18n.Get("child.keep.album").Replace('/', ' ')}/{AlbumSquare}/{TextureName.Replace('/', '\\')}/true";
            });
        }
    }

    /// <summary>Everybody gets one, the first time there is something to put in it.</summary>
    internal static Item? AlbumFor(Farmer me) => me.modData.TryAdd(GivenKey, "1") ? ItemRegistry.Create("(F)" + Album) : null;

    private static Item Of(string kind, string who)
    {
        Item thing = ItemRegistry.Create("(F)" + Prefix + kind);
        thing.modData[WhoKey] = who;
        thing.modData[DayKey] = Game1.Date.TotalDays.ToString(CultureInfo.InvariantCulture);
        return thing;
    }

    internal static Item Drawing(string kind, string who) => Of(kind, who);

    internal static Item Coin(GrownChildProfile child, Farmer me) => Of("coin", child.DisplayName);

    private static Furniture? At(Vector2 world)
    {
        if (Game1.currentLocation is not { } place)
            return null;
        foreach (Furniture thing in place.furniture)
        {
            if (thing.heldObject.Value is Furniture { ItemId: Album } && thing.GetBoundingBox().Contains(world) && Vector2.Distance(thing.GetBoundingBox().Center.ToVector2(), Game1.player.StandingPixel.ToVector2()) < 170f)
                return (Furniture)thing.heldObject.Value;
            if (!thing.ItemId.StartsWith(Prefix, StringComparison.Ordinal) || Vector2.Distance(thing.GetBoundingBox().Center.ToVector2(), Game1.player.StandingPixel.ToVector2()) > 230f)
                continue;
            Rectangle box = thing.GetBoundingBox();
            if (thing.ItemId == Album ? new Rectangle(box.X, box.Y - 32, 64, 96).Contains(world) : box.Contains(world))
                return thing;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } thing)
            return false;
        if (thing.ItemId == Album)
            Game1.activeClickableMenu = new AlbumRoom();
        else if (WordsOf(thing) is { } words)
            Game1.drawObjectDialogue(words);
        else
            return false;
        return true;
    }

    /// <summary>The line that is read when it is touched: who made it, and when.</summary>
    internal static string? WordsOf(Furniture thing)
    {
        if (!thing.ItemId.StartsWith(Prefix, StringComparison.Ordinal) || !thing.modData.TryGetValue(WhoKey, out string? who))
            return null;
        thing.modData.TryGetValue(DayKey, out string? raw);
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int day);
        string kind = thing.ItemId[Prefix.Length..];
        return I18n.Get(HasOwnWords(kind) ? $"child.keep.{kind}.read" : "child.keep.drawing.read", new { childName = who, what = I18n.Get("child.keep." + kind), date = FamilyLife.DateOf(day) });
    }
}
