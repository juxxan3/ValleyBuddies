using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>The garage that Robin builds on the farm for the karts. Whoever has a hangar can keep them beside it.</summary>
internal static class Garage
{
    public const string BuildingId = "juxxan.valleybuddies_Garage";
    public const int Price = 250_000, Days = 3;

    private const string ActionId = "juxxan.valleybuddies_Garage", TextureName = "juxxan.valleybuddies/garage", MailId = "juxxan.valleybuddies_GarageLetter";
    private const uint Known = 300_000;

    /// <summary>Its drawing: how large it is, and where the left side of the building and the ground are in it.</summary>
    private const int PageWide = 80, PageTall = 112, PageLeft = 8, PageUnder = 1;

    /// <summary>Where the first kart waits: before the gate. It is looked for now and then, not in each image.</summary>
    public static Stall? Yard { get; private set; }

    internal static void Initialize(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Buildings");
        GameLocation.RegisterTileAction(ActionId, static (_, _, who, _) => who.IsLocalPlayer && KartBook.Open());
    }

    private static bool IsIt(Building building) => building.buildingType.Value == BuildingId && building.daysOfConstructionLeft.Value <= 0 && !building.isMoving;

    /// <summary>The garage of this farm, wherever Robin has built it.</summary>
    public static Building? Home()
    {
        foreach (GameLocation place in Game1.locations)
        {
            foreach (Building building in place.buildings)
            {
                if (IsIt(building))
                    return building;
            }
        }
        return null;
    }

    /// <summary>Where the karts live today.</summary>
    internal static void Look()
    {
        if (Home() is { } garage && garage.GetParentLocation() is { } place)
            Yard = new Stall(place.NameOrUniqueName, new Vector2(garage.tileX.Value + Fieldworks.GarageCols / 2f, garage.tileY.Value + Fieldworks.GarageRows + 0.7f), MathHelper.Pi);
        else if (Hangar.Home() is { Hangar: { } hangar } strip)
            Yard = new Stall(strip.Place, new Vector2(hangar.tileX.Value + 1f, hangar.tileY.Value + hangar.tilesHigh.Value + 0.9f), MathHelper.Pi);
        else
            Yard = null;
    }

    /// <summary>When somebody has earned enough to have such ideas, Robin writes.</summary>
    internal static void NewDay()
    {
        Look();
        Farmer me = Game1.player;
        if (TogetherOptions.Current.Flights && me.totalMoneyEarned >= Known && !me.hasOrWillReceiveMail(MailId) && Yard == null)
            Game1.mailbox.Add(MailId);
    }

    internal static void Forget() => Yard = null;

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFrom(Picture, AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/mail"))
        {
            e.Edit(static asset => asset.AsDictionary<string, string>().Data[MailId] = I18n.Get("air.mail.garage") + "[#]" + I18n.Get("air.mail.garage.title"));
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Buildings"))
        {
            e.Edit(static asset => asset.AsDictionary<string, BuildingData>().Data[BuildingId] = new BuildingData
            {
                Name = I18n.Get("air.garage.name"),
                Description = I18n.Get("air.garage.text"),
                Texture = TextureName,
                SourceRect = new Rectangle(0, 0, PageWide, PageTall),
                SeasonOffset = new Point(PageWide, 0),
                DrawOffset = new Vector2(-PageLeft, PageUnder),
                Size = new Point(Fieldworks.GarageCols, Fieldworks.GarageRows),
                DrawShadow = false,
                FadeWhenBehind = true,
                Builder = "Robin",
                // one is enough for everybody
                BuildCondition = $"{Hangar.QueryId}, BUILDINGS_CONSTRUCTED All {BuildingId} 0 0 true",
                BuildCost = Price,
                BuildDays = Days,
                BuildMaterials = new List<BuildingMaterial>
                {
                    new() { ItemId = "(O)709", Amount = 100 },
                    new() { ItemId = "(O)336", Amount = 20 },
                    new() { ItemId = "(O)787", Amount = 3 }
                },
                DefaultAction = ActionId
            });
        }
    }

    /// <summary>The garage in the four seasons, one beside the other.</summary>
    private static Texture2D Picture()
    {
        var all = new uint[PageWide * 4 * PageTall];
        for (int season = 0; season < 4; season++)
        {
            var page = new Miniature(PageWide, PageTall, new Point(PageWide / 2, PageTall - 1 - PageUnder - Fieldworks.GarageRows * 8 + 1));
            page.Clear();
            page.Add(Strips.Outdoors(Fieldworks.Garage, season), 0f);
            page.Outline();
            for (int y = 0; y < PageTall; y++)
                Array.Copy(page.Page, y * PageWide, all, y * PageWide * 4 + season * PageWide, PageWide);
        }
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, PageWide * 4, PageTall);
        texture.SetData(all);
        return texture;
    }
}
