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
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>The great hangar that Robin builds on the farm: a building of the game like any other, that one can go into.</summary>
internal static class Hangar
{
    public const string BuildingId = "juxxan.valleybuddies_Hangar", ActionId = "juxxan.valleybuddies_Hangar";
    public const int Price = 1_000_000, Days = 5;

    /// <summary>From its left side to the middle of its gate, in tiles.</summary>
    public const float Gate = (Fieldworks.HangarCols * 8 + Fieldworks.GateX) / 16f;

    /// <summary>Its drawing: how large it is, and where the left side of the building and the ground are in it.</summary>
    private const int PageWide = 176, PageTall = 170, PageLeft = 8, PageUnder = 1;

    private const string TextureName = "juxxan.valleybuddies/hangar", MailId = "juxxan.valleybuddies_HangarLetter";
    private const uint Famous = 1_000_000;

    /// <summary>What Robin asks before she offers it: whether there are flights. The answer is always the one of the options of right now.</summary>
    internal const string QueryId = "juxxan.valleybuddies_FLIGHTS";

    internal static void Initialize(IModHelper helper)
    {
        GameStateQuery.Register(QueryId, static (_, _) => TogetherOptions.Current.Flights);
        helper.Events.Content.AssetRequested += OnAssetRequested;
        // its name and Robin's words for it are written into the data in the language of that moment
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Buildings");
        GameLocation.RegisterTileAction(ActionId, static (place, _, who, tile) => who.IsLocalPlayer && Enter(place, tile));
    }

    // ------------------------------------------------------------------ where it is
    private static bool IsIt(Building building) => building.buildingType.Value == BuildingId && building.daysOfConstructionLeft.Value <= 0 && !building.isMoving;

    /// <summary>The hangar of a place, if it has one and it is finished.</summary>
    public static Strip? In(string place) => Game1.getLocationFromName(place) is { } where ? In(where) : null;

    public static Strip? In(GameLocation place)
    {
        foreach (Building building in place.buildings)
        {
            if (IsIt(building))
                return new Strip(place.NameOrUniqueName, new Point(building.tileX.Value, building.tileY.Value), 0, building);
        }
        return null;
    }

    /// <summary>The hangar of this farm, wherever Robin has built it.</summary>
    public static Strip? Home()
    {
        if (In("Farm") is { } here)
            return here;
        foreach (GameLocation place in Game1.locations)
        {
            if (place.buildings.Count > 0 && In(place) is { } there)
                return there;
        }
        return null;
    }

    /// <summary>The hangar in whose inside somebody is, if they are in one.</summary>
    public static Strip? Around(GameLocation? inside)
    {
        if (inside?.ParentBuilding is not { } building || !IsIt(building) || building.GetParentLocation() is not { } place)
            return null;
        return new Strip(place.NameOrUniqueName, new Point(building.tileX.Value, building.tileY.Value), 0, building);
    }

    /// <summary>Its gate is always open, so one can also go in that way.</summary>
    private static bool Enter(GameLocation place, Point tile)
    {
        Building? building = place.getBuildingAt(tile.ToVector2());
        if (building?.GetIndoors() is not { } inside || inside.warps.Count == 0)
            return false;
        if (Game1.player.mount != null)
        {
            Game1.showRedMessage(Game1.content.LoadString("Strings\\Buildings:DismountBeforeEntering"));
            return false;
        }
        place.playSound("doorClose", tile.ToVector2());
        Game1.warpFarmer(inside.NameOrUniqueName, inside.warps[0].X, inside.warps[0].Y - 1, 0, isStructure: true);
        return true;
    }

    // ------------------------------------------------------------------ Robin
    /// <summary>When somebody has earned enough to have such ideas, Robin writes.</summary>
    internal static void NewDay()
    {
        Farmer me = Game1.player;
        if (TogetherOptions.Current.Flights && me.totalMoneyEarned >= Famous && !me.hasOrWillReceiveMail(MailId) && Home() == null)
            Game1.mailbox.Add(MailId);
    }

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFrom(Picture, AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/mail"))
        {
            e.Edit(static asset => asset.AsDictionary<string, string>().Data[MailId] = I18n.Get("air.mail.robin") + "[#]" + I18n.Get("air.mail.robin.title"));
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Buildings"))
        {
            e.Edit(static asset => asset.AsDictionary<string, BuildingData>().Data[BuildingId] = new BuildingData
            {
                Name = I18n.Get("air.hangar.name"),
                Description = I18n.Get("air.hangar.text"),
                Texture = TextureName,
                SourceRect = new Rectangle(0, 0, PageWide, PageTall),
                SeasonOffset = new Point(PageWide, 0),
                DrawOffset = new Vector2(-PageLeft, PageUnder),
                BuildMenuDrawOffset = new Point(0, -44),
                Size = new Point(Fieldworks.HangarCols, Fieldworks.HangarRows),
                HumanDoor = new Point(Fieldworks.DoorCol, Fieldworks.HangarRows - 1),
                DrawShadow = false,
                FadeWhenBehind = true,
                Builder = "Robin",
                // one is enough for everybody
                BuildCondition = $"{QueryId}, BUILDINGS_CONSTRUCTED All {BuildingId} 0 0 true",
                BuildCost = Price,
                BuildDays = Days,
                BuildMaterials = new List<BuildingMaterial>
                {
                    new() { ItemId = "(O)709", Amount = 200 },
                    new() { ItemId = "(O)337", Amount = 50 },
                    new() { ItemId = "(O)787", Amount = 10 }
                },
                IndoorMap = HangarRoom.MapName,
                DefaultAction = ActionId
            });
        }
    }

    // ------------------------------------------------------------------ how it looks
    private static Miniature Page() => new(PageWide, PageTall, new Point(PageWide / 2, PageTall - 1 - PageUnder - Fieldworks.HangarRows * 8 + 1));

    /// <summary>The hangar in the four seasons, one beside the other.</summary>
    private static Texture2D Picture()
    {
        var all = new uint[PageWide * 4 * PageTall];
        for (int season = 0; season < 4; season++)
        {
            Miniature page = Page();
            page.Clear();
            page.Add(Strips.Outdoors(Fieldworks.Hangar, season), 0f);
            page.Outline();
            for (int y = 0; y < PageTall; y++)
                Array.Copy(page.Page, y * PageWide, all, y * PageWide * 4 + season * PageWide, PageWide);
        }
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, PageWide * 4, PageTall);
        texture.SetData(all);
        return texture;
    }

    /// <summary>What can be seen of a plane through the gate, from the threshold inwards, in the light that there is in there.</summary>
    internal static uint[] Peek(VoxelModel plane)
    {
        Miniature page = Page();
        page.Clear();
        page.Add(plane, MathHelper.Pi - 0.12f, new Vector3(Fieldworks.GateX, plane.Legs + 1f, 12f), 0.5f);
        page.Outline();
        int sill = page.Middle.Y + 38;                  // the line of the ground at the gate
        for (int y = 0; y < PageTall; y++)
        {
            for (int x = 0; x < PageWide; x++)
            {
                int at = y * PageWide + x;
                if (page.Page[at] >> 24 == 0)
                    continue;
                page.Page[at] = Fieldworks.InGate(x - page.Middle.X, sill - y) ? Ink.Shade(page.Page[at], y < sill - 26 ? 120 : y < sill - 12 ? 176 : 222) : 0;
            }
        }
        return page.Page;
    }

    internal static Point PeekSize => new(PageWide, PageTall);

    /// <summary>The corner of the drawing of a hangar, in the world.</summary>
    internal static Vector2 CornerOf(Building building) => new Vector2(building.tileX.Value * 64f - PageLeft * 4f, (building.tileY.Value + building.tilesHigh.Value) * 64f + PageUnder * 4f - PageTall * 4f);
}
