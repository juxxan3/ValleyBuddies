using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;
using xTile;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>
/// The shop of a grown child, as a building: it stands beside their home with its name on the sign and two of the things they
/// sell in the window. The child pays for it, and the player chooses where it goes.
/// </summary>
internal static class ShopHouse
{
    /// <summary>What another player has decided about the shop of their child.</summary>
    public sealed class Note
    {
        public string Who { get; set; } = string.Empty;
        public string What { get; set; } = string.Empty;
        public int X { get; set; } = -1;
        public int Y { get; set; } = -1;
    }

    internal const string BuildingId = "Juxxan.ValleyBuddies_ChildShop", Kind = "ChildShop", MapName = "juxxan.valleybuddies_ChildShop";
    internal const int Cols = 6, Rows = 3, BuildDays = 3, Price = 2500;
    /// <summary>What a child never spends on the works, so that they are not left with nothing.</summary>
    private const int PocketMoney = 200;
    internal static readonly Point Door = new(4, 2);

    /// <summary>How long they wait before they ask again.</summary>
    private const int AskAgainAfter = 5, AfterDemolition = 28, AfterNot = 14;

    private const string TextureStem = "juxxan.valleybuddies/childshop_", SignAction = "juxxan.valleybuddies_ShopSign", CareerKey = "juxxan3.ValleyBuddies/shopCareer", NewKey = "juxxan3.ValleyBuddies/shopNew";
    private static readonly string[] Careers = { "farmer", "rancher", "fisher" };

    /// <summary>Its drawing: how large it is, where the left side of the building is, and where the sign, the window and the lamp are in it.</summary>
    private const int PageWide = 112, PageTall = 128, PageLeft = 8;
    private static readonly Vector2 Sign = new(56f, 67.5f), Lamp = new(94f, 89.5f), Pane = new(39f, 95f);
    private const float SignWide = 69f;

    internal static string CareerOf(GrownChildProfile child) => child.IsFisher ? "fisher" : child.IsRancher ? "rancher" : "farmer";

    internal static void Initialize(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        // its name is written into the data in the language of that moment
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Buildings");
        // the sign with the hours: touching the shop anywhere but on its door
        GameLocation.RegisterTileAction(SignAction, static (place, _, who, tile) =>
        {
            if (!who.IsLocalPlayer || place.getBuildingAt(tile.ToVector2()) is not { } house || !IsOne(house) || Find(OwnerOf(house)) is not { } child)
                return false;
            ShopWeek.ReadHours(child);
            return true;
        });
        TogetherPost.On<Note>("shop.house", static (_, note) =>
        {
            if (Context.IsMainPlayer)
                Keep(note);
        });
    }

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.StartsWith(TextureStem))
        {
            string career = e.NameWithoutLocale.Name[TextureStem.Length..];
            if (Careers.Contains(career))
                e.LoadFromModFile<Texture2D>($"assets/shop/house_{career}.png", AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Maps/" + MapName))
        {
            e.LoadFromModFile<Map>("assets/shop/childshop.tmx", AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/ChairTiles"))
        {
            // the two stools of the shop
            e.Edit(static asset =>
            {
                IDictionary<string, string> chairs = asset.AsDictionary<string, string>().Data;
                chairs["childshop/1/0"] = "1/1/right/default/-1/-1/false";
                chairs["childshop/2/0"] = "1/1/left/default/-1/-1/false";
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Buildings"))
        {
            e.Edit(static asset => asset.AsDictionary<string, BuildingData>().Data[BuildingId] = new BuildingData
            {
                Name = I18n.Get("shop.child.name"),
                Description = I18n.Get("shop.child.desc"),
                Texture = TextureStem + Careers[0],
                Skins = Careers.Skip(1).Select(static career => new BuildingSkin { Id = career, Texture = TextureStem + career }).ToList(),
                SourceRect = new Rectangle(0, 0, PageWide, PageTall),
                SeasonOffset = new Point(PageWide, 0),
                DrawOffset = new Vector2(-PageLeft, 0f),
                Size = new Point(Cols, Rows),
                HumanDoor = Door,
                DrawShadow = true,
                FadeWhenBehind = true,
                Builder = "Robin",
                // only the child can ask for it
                BuildCondition = "FALSE",
                BuildCost = 0,
                BuildDays = BuildDays,
                IndoorMap = MapName,
                DefaultAction = SignAction
            });
        }
    }

    // ------------------------------------------------------------------ whose is each one
    internal static bool IsOne(Building? house) => house?.buildingType.Value == BuildingId;

    private static string OwnerOf(Building house) => house.modData.TryGetValue(GrownChildEstateBuilderService.EstateOwnerModDataKey, out string? id) ? id : string.Empty;

    internal static GrownChildProfile? Find(string id) => id.Length > 0 && GrownChildRegistryService.Instance.TryGetProfile(id, out GrownChildProfile? child) ? child : null;

    /// <summary>The shop of a child, wherever it is, finished or not.</summary>
    internal static (Building House, GameLocation Place)? Of(GrownChildProfile child)
    {
        foreach (GameLocation place in Game1.locations)
        {
            foreach (Building house in place.buildings)
            {
                if (IsOne(house) && OwnerOf(house) == child.ChildNpcId)
                    return (house, place);
            }
        }
        return null;
    }

    internal static bool IsFinished(Building house) => house.daysOfConstructionLeft.Value <= 0 && !house.isMoving;

    /// <summary>The finished shop of a child, if they have one.</summary>
    internal static (Building House, GameLocation Place, GameLocation Inside)? Standing(GrownChildProfile child) =>
        Of(child) is { } shop && IsFinished(shop.House) && shop.House.GetIndoors() is { } inside ? (shop.House, shop.Place, inside) : null;

    /// <summary>Whether the opening day has already been. A shop that Robin has just built waits for its own.</summary>
    internal static bool IsOpen(GrownChildProfile child) => !FamilyLife.IsOn || FamilyLife.AlbumOf(child).Has(ChildAlbum.Shop) && !IsNew(child);

    private static bool IsNew(GrownChildProfile child) => Of(child) is { } shop && shop.House.modData.ContainsKey(NewKey);

    /// <summary>The ribbon has been cut: from now on this is a shop like any other.</summary>
    internal static void HasOpened(GrownChildProfile child)
    {
        if (Of(child) is not { } shop)
            return;
        shop.House.modData.Remove(NewKey);
        child.ShopOpenedOn = Game1.Date.TotalDays;
        ShopWeek.Forget();
    }

    /// <summary>A shop that was already open before this version keeps its opening day.</summary>
    internal static void Remember(Building house, GrownChildProfile child)
    {
        if (child.ShopOpenedOn <= 0 && !house.modData.ContainsKey(NewKey) && FamilyLife.AlbumOf(child) is var album && album.Has(ChildAlbum.Shop))
            child.ShopOpenedOn = Math.Max(1, album.DayOf(ChildAlbum.Shop));
    }

    internal static bool Is(GameLocation? place) => place?.mapPath.Value?.EndsWith(MapName, StringComparison.Ordinal) == true;

    /// <summary>The child in whose shop somebody is.</summary>
    internal static GrownChildProfile? ChildOf(GameLocation? inside)
    {
        if (!Is(inside))
            return null;
        if (inside!.ParentBuilding is { } parent && IsOne(parent))
            return Find(OwnerOf(parent));
        foreach (GameLocation place in Game1.locations)
        {
            foreach (Building house in place.buildings)
            {
                if (IsOne(house) && house.GetIndoorsName() == inside.NameOrUniqueName)
                    return Find(OwnerOf(house));
            }
        }
        return null;
    }

    /// <summary>Whether the child is in their shop right now.</summary>
    internal static bool IsIn(GrownChildProfile child) => FamilyLife.NpcOf(child)?.currentLocation is { } place && ChildOf(place) == child;

    /// <summary>A child who lives in a cottage that Robin has built can have a shop beside it.</summary>
    internal static GameLocation? HomeMap(GrownChildProfile child) =>
        GrownChildIndependenceService.FindAssignedCottageBuildingWithLocation(child, out GameLocation? place) is { } home && home.daysOfConstructionLeft.Value <= 0 && place?.IsBuildableLocation() == true ? place : null;

    /// <summary>Whether something can be built where they live. In the house of the island they have the shop in one of its rooms.</summary>
    internal static bool HasLand(GrownChildProfile child) => GrownChildTerritoryHelper.ResolveTerritoryLocation(child)?.IsBuildableLocation() == true;

    /// <summary>The inside of their shop on the five days of the week when they work in it. The other two are for their own work and to rest.</summary>
    private static GameLocation? RoomToday(GrownChildProfile child) =>
        FamilyLife.IsOn && ShopWeek.ChildKeeps(child) && Standing(child) is { } shop && IsOpen(child) ? shop.Inside : null;

    internal static bool OpensToday(GrownChildProfile child) => RoomToday(child) != null;

    /// <summary>
    /// They come at ten to twelve, look after the workshop for half an hour and are behind the counter until five. A farmer who still has something to pick, to water or to plant does that first,
    /// and is in the shop by half past one at the latest.
    /// </summary>
    internal static ChildScheduledStop? CounterStop(GrownChildProfile child, int time)
    {
        if (time is < 1020 or >= 1700 || RoomToday(child) is not { } room || time < 1150 && !IsOnTheWay(child) && time < SetsOff(FamilyLife.NpcOf(child)?.currentLocation, Standing(child)?.Place) || time < 1600 && GrownChildHouseholdRoutineService.IsMarnieOpenToday() && GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(child, out _)
            || time < 1330 && IsGardenFirst(child))
            return null;
        // if whoever has kept the shop goes to their own job now, the counter comes first
        if (time == Game1.timeOfDay)
            OnTheWay[child.ChildNpcId] = Game1.Date.TotalDays;
        bool isInWorkshop = SchoolHours.Minutes(time) < ShopWeek.TakesOver && !ShopWeek.IsFirstDay(child) && !ShopWeek.GoesToTown(child);
        return new ChildScheduledStop(room.NameOrUniqueName, isInWorkshop ? ShopWalk.Workshop : ShopWalk.Behind, isInWorkshop ? 0 : 2, "shop_counter", 1150);
    }

    /// <summary>The day on which each one has already set off. Whoever has started to walk to the shop does not turn back.</summary>
    private static readonly Dictionary<string, int> OnTheWay = new(StringComparer.Ordinal);

    private static bool IsOnTheWay(GrownChildProfile child) => OnTheWay.TryGetValue(child.ChildNpcId, out int day) && day == Game1.Date.TotalDays;

    /// <summary>Whoever is working far away sets off earlier, so that they are all in the shop at about ten to twelve.</summary>
    private static int SetsOff(GameLocation? from, GameLocation? place) => from == null || ReferenceEquals(from, place) || from.ParentBuilding != null ? 1150
        : from.Name switch { "Farm" or "FarmHouse" or "BusStop" or "Backwoods" or "Forest" or "AnimalShop" => 1120, "Town" or "SeedShop" => 1050, _ => 1020 };

    /// <summary>The garden is looked at once every ten minutes of the clock. Whoever is already in the shop stays there.</summary>
    private static readonly Dictionary<string, bool> Garden = new(StringComparer.Ordinal);
    private static int _gardenAt = -1;

    private static bool IsGardenFirst(GrownChildProfile child)
    {
        if (!child.IsFarmer || IsIn(child))
            return false;
        int now = Game1.Date.TotalDays * 10000 + Game1.timeOfDay;
        if (now != _gardenAt)
        {
            _gardenAt = now;
            Garden.Clear();
        }
        if (!Garden.TryGetValue(child.ChildNpcId, out bool isFirst))
            Garden[child.ChildNpcId] = isFirst = GrownChildMiniFarmService.GardenCalls(GrownChildTerritoryHelper.ResolveTerritoryLocation(child), child);
        return isFirst;
    }

    private static readonly HashSet<string> Due = new(StringComparer.Ordinal);
    private static int _dueAt = -1;

    /// <summary>Whether it is time for the child to be behind the counter. This is asked very often, so the answer is kept until the clock changes.</summary>
    internal static bool IsDue(string id)
    {
        if (!Context.IsWorldReady)
            return false;
        int now = Game1.Date.TotalDays * 10000 + Game1.timeOfDay;
        if (now != _dueAt)
        {
            _dueAt = now;
            Due.Clear();
            foreach (GrownChildProfile child in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (child is { IsIndependent: true } && CounterStop(child, Game1.timeOfDay) != null)
                    Due.Add(child.ChildNpcId);
            }
        }
        return Due.Count > 0 && Due.Contains(id);
    }

    internal static void Forget()
    {
        Due.Clear();
        Garden.Clear();
        OnTheWay.Clear();
        ShopWeek.Forget();
        _dueAt = _gardenAt = -1;
    }

    /// <summary>The walk from the farm ends near the counter. The last steps, and the way back to it after a talk, are taken here.</summary>
    internal static void KeepBehind()
    {
        foreach (GrownChildProfile child in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (child is not { IsIndependent: true } || CounterStop(child, Game1.timeOfDay) is not { } stop || FamilyLife.NpcOf(child) is not { IsInvisible: false, controller: null } who || !Is(who.currentLocation)
                || who.TilePoint == stop.TargetTile || GrownChildControlArbiter.GetActiveOwner(child.ChildNpcId) is not (ChildControlOwner.None or ChildControlOwner.HouseholdRoutine or ChildControlOwner.ShopCounter) || Game1.dialogueUp && Game1.currentSpeaker == who)
                continue;
            GameLocation shop = who.currentLocation;
            if (!shop.farmers.Any())
            {
                who.Position = stop.TargetTile.ToVector2() * 64f;
                who.faceDirection(stop.FacingDir);
                continue;
            }
            var way = new StardewValley.Pathfinding.PathFindController(who, shop, stop.TargetTile, stop.FacingDir);
            if (way.pathToEndPoint is { Count: > 0 })
                who.controller = way;
        }
    }

    // ------------------------------------------------------------------ to be built
    /// <summary>What has been decided goes to whoever runs the farm.</summary>
    internal static void Send(GrownChildProfile child, string what, Point? where = null)
    {
        var note = new Note { Who = child.ChildNpcId, What = what, X = where?.X ?? -1, Y = where?.Y ?? -1 };
        if (Context.IsMainPlayer)
            Keep(note);
        else
            TogetherPost.Send("shop.house", note);
    }

    private static void Keep(Note note)
    {
        if (Find(note.Who) is not { } child)
            return;
        if (note.What is "later" or "not")
        {
            child.ShopAsksOn = Game1.Date.TotalDays + (note.What == "later" ? AskAgainAfter : AfterNot);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(child, refreshAssetsAndNpc: false);
            return;
        }
        if (note.What != "build" || Of(child) != null || HomeMap(child) is not { } place)
            return;
        Point? where = note.X >= 0 ? new Point(note.X, note.Y) : null;
        Building? site = GrownChildEstateBuilderService.Instance.RaiseShop(child, place, where, BuildDays);
        bool isUp = site != null;
        if (site != null && child.ShopOpenedOn <= 0)
            site.modData[NewKey] = "1";
        Farmer? parent = Game1.GetPlayer(child.OwnerFarmerId);
        if (parent != null)
        {
            ModEntry.MultiplayerSync?.SendPrivateNotice(parent.UniqueMultiplayerID, I18n.Get(isUp ? "shop.child.hud.building" : "shop.child.hud.noroom", new { childName = child.DisplayName, many = BuildDays }),
                isError: false, hudType: HUDMessage.newQuest_type);
        }
        if (!isUp)
            return;
        // what they need for seeds, hay or bait stays in their pocket
        int paid = Math.Clamp(Math.Min(GrownChildEconomyService.GetSpendableGold(child), child.SavingsGold - PocketMoney), 0, Price);
        child.SavingsGold -= paid;
        if (paid > 0)
            GrownChildEconomyService.Instance.RecordLedgerTransaction(child, -paid, "estate_build", LedgerWords.Of("shop.child.name"));
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(child, refreshAssetsAndNpc: false);
    }

    /// <summary>The player has taken it down: some time goes by before they think of it again.</summary>
    internal static void Demolished(GrownChildProfile child) => child.ShopAsksOn = Game1.Date.TotalDays + AfterDemolition;

    /// <summary>The awning changes when the child changes what they live from. Any other look chosen at Robin's stays.</summary>
    internal static void Dress(Building house, GrownChildProfile child)
    {
        string career = CareerOf(child);
        if (house.modData.TryGetValue(CareerKey, out string? before) && before == career)
            return;
        house.modData[CareerKey] = career;
        house.skinId.Value = career == Careers[0] ? null : career;
    }

    /// <summary>The shop has just gone to another map: its lamp does not stay behind, and the hours are looked at again.</summary>
    internal static void HasMoved(Building house)
    {
        Game1.currentLightSources?.Remove(LampOf(house));
        Forget();
    }

    private static string LampOf(Building house) => "juxxan.valleybuddies_ShopLamp_" + house.id.Value;

    /// <summary>The tile in front of the door.</summary>
    internal static Point Step(Building house) => new(house.tileX.Value + Door.X, house.tileY.Value + Rows);

    // ------------------------------------------------------------------ how it looks
    private static Vector2 CornerOf(Building house) => new Vector2(house.tileX.Value * 64f - PageLeft * 4f, (house.tileY.Value + house.tilesHigh.Value) * 64f - PageTall * 4f);

    /// <summary>The sign, the window and, when it gets dark, the light.</summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        foreach (Building house in place.buildings)
        {
            if (!IsOne(house) || !IsFinished(house) || Find(OwnerOf(house)) is not { } child)
                continue;
            string lamp = LampOf(house);
            bool isDark = Game1.isStartingToGetDarkOut(place);
            Vector2 corner = CornerOf(house);
            if (!isDark)
                Game1.currentLightSources.Remove(lamp);
            else if (!Game1.currentLightSources.TryGetValue(lamp, out LightSource? lit) || lit.position.Value != corner + Lamp * 4f)
                Game1.currentLightSources[lamp] = new LightSource(lamp, LightSource.sconceLight, corner + Lamp * 4f, 1.4f, new Color(0, 50, 110));
            if (!Utility.isOnScreen(corner + new Vector2(PageWide * 2f, PageTall * 2f), PageTall * 4))
                continue;
            float layer = (house.tileY.Value + house.tilesHigh.Value) * 64f / 10000f;
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, corner);
            Color tone = Color.White * house.alpha;
            if (isDark)
                b.Draw(WardrobeModule.Art("assets/shop/lit.png"), at, null, tone, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer + 1E-05f);
            bool isOpen = IsOpen(child);
            if (isOpen)
            {
                (bool isToday, bool isNow) = ShopWeek.Of(child);
                List<Ware> wares = ShopShelf.Of(child);
                for (int i = 0; isToday && i < Math.Min(2, wares.Count); i++)
                    ShopShelf.DrawIcon(b, wares[i].Item, at + (Pane + new Vector2(i * 19f - 9.5f, 0f)) * 4f, 3.4f, layer + 2E-05f, house.alpha);
                if (!isToday)
                    DrawBlind(b, at, layer + 2E-05f, house.alpha);
                if (!isNow)
                    DrawClosed(b, at, layer + 2.2E-05f, house.alpha);
            }
            DrawName(b, isOpen ? FamilyLife.ShopName(child) : I18n.Get("shop.child.soon"), at + Sign * 4f, layer + 3E-05f, house.alpha);
        }
    }

    private static void Bar(SpriteBatch b, Vector2 at, float x, float y, float wide, float tall, Color tone, float layer) =>
        b.Draw(Game1.staminaRect, at + new Vector2(x, y) * 4f, null, tone, 0f, Vector2.Zero, new Vector2(wide, tall) * 4f, SpriteEffects.None, layer);

    /// <summary>On the days when nobody works there, the blind of the window is down.</summary>
    private static void DrawBlind(SpriteBatch b, Vector2 at, float layer, float alpha)
    {
        Bar(b, at, 20f, 90f, 38f, 12f, new Color(238, 218, 176) * alpha, layer);
        for (int i = 0; i < 4; i++)
            Bar(b, at, 20f, 90f + i * 3f, 38f, 1f, (i == 0 ? new Color(150, 98, 60) : new Color(208, 178, 132)) * alpha, layer + 1E-06f);
        Bar(b, at, 20f, 101f, 38f, 1f, new Color(150, 98, 60) * alpha, layer + 1E-06f);
        Bar(b, at, 38.5f, 102f, 1f, 2f, new Color(122, 72, 44) * alpha, layer + 1E-06f);
    }

    /// <summary>The little sign that hangs on the door while nobody can be served.</summary>
    private static void DrawClosed(SpriteBatch b, Vector2 at, float layer, float alpha)
    {
        string words = I18n.Get("shop.child.sign.closed");
        Vector2 size = Game1.smallFont.MeasureString(words);
        float scale = Math.Min(0.62f, 64f / Math.Max(1f, size.X));
        Bar(b, at, 79.5f, 96f, 1f, 3f, new Color(70, 38, 28) * alpha, layer);
        Bar(b, at, 71f, 98f, 18f, 9f, new Color(70, 38, 28) * alpha, layer + 1E-06f);
        Bar(b, at, 72f, 99f, 16f, 7f, new Color(250, 238, 208) * alpha, layer + 2E-06f);
        b.DrawString(Game1.smallFont, words, at + new Vector2(80f, 102.9f) * 4f, new Color(150, 40, 36) * alpha, 0f, new Vector2(MathF.Round(size.X / 2f), MathF.Round(size.Y / 2f)), scale, SpriteEffects.None, layer + 3E-06f);
    }

    private static void DrawName(SpriteBatch b, string name, Vector2 middle, float layer, float alpha)
    {
        SpriteFont font = Game1.smallFont;
        Vector2 size = font.MeasureString(name);
        float scale = Math.Min(1.15f, SignWide * 4f / Math.Max(1f, size.X));
        var origin = new Vector2(MathF.Round(size.X / 2f), MathF.Round(size.Y / 2f) - 2f);
        b.DrawString(font, name, middle + new Vector2(2f, 2f), new Color(255, 226, 160) * (0.55f * alpha), 0f, origin, scale, SpriteEffects.None, layer);
        b.DrawString(font, name, middle, new Color(84, 36, 22) * alpha, 0f, origin, scale, SpriteEffects.None, layer + 1E-06f);
    }
}
