using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>Somewhere a plane can stand: the hangar of a farm, a little strip in a town or, where there is no room for one, a post with a cloud tied to it.</summary>
/// <param name="Place">The name of the place.</param>
/// <param name="Corner">The first of its tiles.</param>
/// <param name="Ready">The day of the farm from which it can be used.</param>
internal sealed record Strip(string Place, Point Corner, int Ready = 0, Building? Hangar = null, bool IsPost = false)
{
    /// <summary>What it takes up on the ground, in tiles.</summary>
    public Point Size => SizeOf(IsPost);

    public static Point SizeOf(bool isPost) => isPost ? new(1, 1) : new(Fieldworks.Cols, Fieldworks.Rows);

    /// <summary>Its middle, in tiles of the place.</summary>
    public Vector2 Middle => new(Corner.X + Size.X / 2f, Corner.Y + Size.Y / 2f);

    /// <summary>Where the middle of the plane is, in tiles of the place, and how high it stands over the ground.</summary>
    public Vector2 Stand => Hangar != null ? new(Hangar.tileX.Value + Ground.Hangar.Gate, Hangar.tileY.Value + Hangar.tilesHigh.Value + 2.4f) : IsPost ? Middle : Middle - new Vector2(0.35f, 0f);

    public float Rise => Hangar != null || IsPost ? 0f : Fieldworks.Deck / (float)Island.T;

    /// <summary>Where the first one that arrives waits.</summary>
    public Berth First => IsPost ? new(0f, Berths.High) : default;

    public bool IsReady => Hangar != null || Game1.Date.TotalDays >= Ready;

    /// <summary>The tile where whoever gets off the plane is: at the foot of a strip or of a post, or before the small door of the hangar.</summary>
    public Point Steps => Hangar != null ? new(Hangar.tileX.Value + Fieldworks.DoorCol, Hangar.tileY.Value + Hangar.tilesHigh.Value) : new(Corner.X + (IsPost ? 0 : 1), Corner.Y + Size.Y);
}

/// <summary>
/// The strips of the towns. Robin builds them where the farmer has said, and the farm remembers them: in the map they are only
/// there while somebody plays, so a save without this mod has nothing strange in it.
/// </summary>
internal static class Strips
{
    public const string BuildingId = "juxxan.valleybuddies_Strip", PostId = "juxxan.valleybuddies_Post", ActionId = "juxxan.valleybuddies_Strip";
    public const int Price = 50_000;

    private const string DataKey = "juxxan.valleybuddies/Strips", TextureName = "juxxan.valleybuddies/strip", PostTexture = "juxxan.valleybuddies/post", PostMark = "post";
    private const int PageWide = 82, PageTall = 86, PostWide = 34, PostTall = 48;

    private static string? _raised;

    internal static void Initialize(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.GameLoop.Saving += (_, _) => Fold();
        GameLocation.RegisterTileAction(ActionId, static (place, _, who, _) => who.IsLocalPlayer && AirPort.Greet(place));
    }

    // ------------------------------------------------------------------ which ones there are
    /// <summary>The strips that somebody has paid for, whether they are finished or not.</summary>
    public static IReadOnlyList<Strip> Built()
    {
        string all = Game1.getFarm()?.modData.GetValueOrDefault(DataKey, string.Empty) ?? string.Empty;
        if (all == _read)
            return _built;                                      // it is asked many times in each image
        var found = new List<Strip>();
        foreach (string one in all.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] part = one.Split(':', ',');
            if (part.Length >= 4 && int.TryParse(part[1], out int x) && int.TryParse(part[2], out int y) && int.TryParse(part[3], out int day))
                found.Add(new Strip(part[0], new Point(x, y), day, IsPost: part.Length > 4 && part[4] == PostMark));
        }
        (_read, _built) = (all, found);
        return found;
    }

    private static string _read = string.Empty;
    private static IReadOnlyList<Strip> _built = Array.Empty<Strip>();

    /// <summary>Where a plane can stand in this place, if it can.</summary>
    public static Strip? At(string place)
    {
        if (Hangar.In(place) is { } home)
            return home;
        foreach (Strip strip in Built())
        {
            if (string.Equals(strip.Place, place, StringComparison.OrdinalIgnoreCase))
                return strip;
        }
        return null;
    }

    /// <summary>Remembers a strip or a post. Whoever keeps the farm raises it.</summary>
    public static void Order(string place, Point corner, int days = 1, bool isPost = false)
    {
        IEnumerable<Strip> others = Built().Where(each => !string.Equals(each.Place, place, StringComparison.OrdinalIgnoreCase));
        Keep(others.Append(new Strip(place, corner, Game1.Date.TotalDays + days, IsPost: isPost)));
    }

    public static void Remove(string place) => Keep(Built().Where(each => !string.Equals(each.Place, place, StringComparison.OrdinalIgnoreCase)));

    private static void Keep(IEnumerable<Strip> strips) =>
        Game1.getFarm().modData[DataKey] = string.Join(";", strips.Select(static each => string.Create(CultureInfo.InvariantCulture, $"{each.Place}:{each.Corner.X},{each.Corner.Y},{each.Ready}") + (each.IsPost ? "," + PostMark : string.Empty)).ToArray());

    /// <summary>Whether a building is one of these: a strip or a post.</summary>
    public static bool IsOne(Building building) => building.buildingType.Value is BuildingId or PostId;

    /// <summary>The festival of a day: where it is and until what time.</summary>
    private static (int Day, string? Place, int Until) _festival = (-1, null, 0);

    /// <summary>Why nobody can land there now: the end of a key of the texts, or nothing when they can.</summary>
    /// <remarks>With a festival the rule is the one of the game for whoever walks in: until it is over, that place is only for the festival.</remarks>
    public static string? WhyClosed(string place)
    {
        if (Game1.timeOfDay >= 2530)
            return "late";
        int today = Game1.Date.TotalDays;
        if (_festival.Day != today)
            _festival = Utility.isFestivalDay() && Event.tryToLoadFestivalData($"{Utility.getSeasonKey(Game1.season)}{Game1.dayOfMonth}", out _, out _, out string where, out _, out int until) ? (today, where, until) : (today, null, 0);
        return Game1.timeOfDay <= _festival.Until && string.Equals(_festival.Place, place, StringComparison.OrdinalIgnoreCase) ? "festival" : null;
    }

    // ------------------------------------------------------------------ in the map
    /// <summary>Puts on the maps the ones that are finished, and takes away the ones that are not there any more.</summary>
    public static void Raise()
    {
        if (!Context.IsMainPlayer || !Context.IsWorldReady)
            return;
        string now = Game1.getFarm().modData.GetValueOrDefault(DataKey, string.Empty) + "@" + Game1.Date.TotalDays;
        if (now == _raised)
            return;
        Fold();
        _raised = now;
        foreach (Strip strip in Built())
        {
            if (!strip.IsReady || Game1.getLocationFromName(strip.Place) is not { Map.Layers.Count: > 0 } place)
                continue;
            foreach (GameLocation each in Copies(place))
            {
                if (Clash(each, strip))
                    continue;
                each.buildings.Add(new Building(strip.IsPost ? PostId : BuildingId, strip.Corner.ToVector2()));
            }
        }
    }

    /// <summary>The place, and the map that takes its place in some festivals.</summary>
    private static IEnumerable<GameLocation> Copies(GameLocation place)
    {
        yield return place;
        if (World.Atlas.Today(place.NameOrUniqueName) is { } today && !ReferenceEquals(today, place))
            yield return today;
    }

    /// <summary>Whether somebody has put something else there since.</summary>
    private static bool Clash(GameLocation place, Strip strip)
    {
        var area = new Rectangle(strip.Corner, strip.Size);
        foreach (Building other in place.buildings)
        {
            if (area.Intersects(new Rectangle(other.tileX.Value, other.tileY.Value, other.tilesWide.Value, other.tilesHigh.Value)))
                return true;
        }
        return false;
    }

    /// <summary>Takes them away, so they do not stay in a save.</summary>
    public static void Fold()
    {
        _raised = null;
        if (!Context.IsMainPlayer)
            return;
        foreach (GameLocation place in Game1.locations)
        {
            for (int i = place.buildings.Count - 1; i >= 0; i--)
            {
                if (IsOne(place.buildings[i]))
                    place.buildings.RemoveAt(i);
            }
        }
    }

    public static void Forget()
    {
        (_raised, _festival) = (null, (-1, null, 0));
        Open(false);
    }

    // ------------------------------------------------------------------ during a scene
    /// <summary>Whether a scene is being told. Whoever wrote it did not know that there would be a strip, so it steps aside until the end.</summary>
    public static bool IsAside => Game1.eventUp && Game1.CurrentEvent is { isFestival: false };

    private static readonly string[] Ids = { BuildingId, PostId };
    private static readonly BuildingData?[] Shut = new BuildingData?[2], Opened = new BuildingData?[2];

    /// <summary>Before each step of the game: while a scene lasts nobody sees a strip nor stumbles over it. Afterwards the game itself brings it back little by little.</summary>
    /// <remarks>
    /// Only for this screen: another player may be using it. The screens of one computer share what the game knows of the
    /// buildings, so each of them says how it wants it just before its own step.
    /// </remarks>
    public static void StepAside()
    {
        bool isAside = IsAside;
        Open(isAside);
        if (!isAside || Game1.currentLocation is not { } place)
            return;
        foreach (Building building in place.buildings)
        {
            if (IsOne(building))
                building.alpha = MathF.Max(0f, building.alpha - 0.17f);         // the game gives back 0.05 in each step
        }
    }

    /// <summary>Changes what the game knows of the strips and the posts, between solid and open to whoever walks.</summary>
    private static void Open(bool isOpen)
    {
        if (Game1.buildingData is not { } all)
            return;
        for (int k = 0; k < Ids.Length; k++)
        {
            if (!all.TryGetValue(Ids[k], out BuildingData? now) || isOpen == ReferenceEquals(now, Opened[k]))
                continue;
            if (isOpen)
                (Shut[k], all[Ids[k]]) = (now, Opened[k] ??= Facts(k == 1, isOpen: true));
            else if (Shut[k] is { } solid)
                all[Ids[k]] = solid;
        }
    }

    // ------------------------------------------------------------------ what the game has to know
    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFrom(static () => Picture(isPost: false), AssetLoadPriority.Exclusive);
            return;
        }
        if (e.NameWithoutLocale.IsEquivalentTo(PostTexture))
        {
            e.LoadFrom(static () => Picture(isPost: true), AssetLoadPriority.Exclusive);
            return;
        }
        if (!e.NameWithoutLocale.IsEquivalentTo("Data/Buildings"))
            return;
        e.Edit(static asset =>
        {
            IDictionary<string, BuildingData> all = asset.AsDictionary<string, BuildingData>().Data;
            for (int k = 0; k < Ids.Length; k++)
                all[Ids[k]] = Facts(k == 1, isOpen: false);
        });
    }

    private static BuildingData Facts(bool isPost, bool isOpen)
    {
        Point size = Strip.SizeOf(isPost), page = PageOf(isPost);
        return new BuildingData
        {
            Name = I18n.Get(isPost ? "air.post.name" : "air.strip.name"),
            Description = I18n.Get(isPost ? "air.post.text" : "air.strip.text"),
            Texture = isPost ? PostTexture : TextureName,
            SourceRect = new Rectangle(0, 0, page.X, page.Y),
            SeasonOffset = new Point(page.X, 0),
            DrawOffset = new Vector2((size.X * Island.T - page.X) / 2f, 1f),
            Size = size,
            // nobody walks under a plane, so all of it answers to whoever is at its foot
            CollisionMap = string.Join("\n", Enumerable.Repeat(new string(isOpen ? 'O' : 'X', size.X), size.Y)),
            SortTileOffset = isPost ? 0f : 1f,
            DrawShadow = false,
            FadeWhenBehind = false,
            Builder = null,
            DefaultAction = isOpen ? null : ActionId
        };
    }

    private static Point PageOf(bool isPost) => isPost ? new(PostWide, PostTall) : new(PageWide, PageTall);

    /// <summary>The strip, or the post, in the four seasons, one beside the other.</summary>
    private static Texture2D Picture(bool isPost)
    {
        (int wide, int tall) = PageOf(isPost);
        var all = new uint[wide * 4 * tall];
        for (int season = 0; season < 4; season++)
        {
            var page = new Miniature(wide, tall, new Point(wide / 2, tall - 1 - Strip.SizeOf(isPost).Y * Island.T / 2));
            page.Clear();
            page.Add(Outdoors(isPost ? Fieldworks.Post : Fieldworks.Strip, season), 0f);
            page.Outline();
            for (int y = 0; y < tall; y++)
                Array.Copy(page.Page, y * wide, all, y * wide * 4 + season * wide, wide);
        }
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, wide * 4, tall);
        texture.SetData(all);
        return texture;
    }

    private static readonly Dictionary<(VoxelModel, int), VoxelModel> Weathered = new();

    /// <summary>What falls on whatever sleeps outside: snow in winter and, in spring and fall, some petals and some leaves.</summary>
    public static VoxelModel Outdoors(VoxelModel model, int season)
    {
        if (season == (int)Season.Summer)
            return model;
        lock (Weathered)
        {
            if (Weathered.TryGetValue((model, season), out VoxelModel? done))
                return done;
            VoxelModel.Cube[] body = Array.ConvertAll(model.Body, cube =>
            {
                if (cube.Way / 3 % 3 != 2)
                    return cube;                                    // only what looks up
                if (season == (int)Season.Winter)
                    return Grain.Cloud(cube.X + 200f, cube.Z + 200f, 6f, 9) > 0.46f ? cube with { Dye = Dyes.White, Tone = (byte)(Grain.Dice(cube.X + 300, cube.Z + 300) > 0.4f ? 5 : 4) } : cube;
                float dice = Grain.Dice((cube.X >> 1) + 300, (cube.Z >> 1) + 300);
                return dice < 0.975f ? cube : cube with { Dye = (byte)(season == (int)Season.Spring ? Dyes.Pink : dice > 0.988f ? Dyes.Red : Dyes.Orange), Tone = 4 };
            });
            if (Weathered.Count > 24)
                Weathered.Clear();
            return Weathered[(model, season)] = model.Again(body);
        }
    }
}
