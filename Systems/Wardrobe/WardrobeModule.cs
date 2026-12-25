using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Characters;
using StardewValley.Inventories;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.GrownChildren;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// The clothes the companions wear. What you give them is kept, as it is, in a small inventory of the farm (the same kind
/// the game uses for its Junimo chests), so it is saved and every player sees it. Their own pictures are then painted with
/// those clothes on, so they wear them everywhere: walking, sitting, playing the guitar, in a festival or in the menus.
/// </summary>
internal static class WardrobeModule
{
    internal const string Shelf = "juxxan.valleybuddies/Wardrobe/";
    private const string Note = "Wardrobe";

    /// <summary>Those whose pictures are 24 tall and have no clothes to change, but do have a head: the row of their eyes.</summary>
    private static readonly Dictionary<string, int> OnlyHats = new(StringComparer.OrdinalIgnoreCase) { ["Krobus"] = 7, ["Dwarf"] = 12 };

    /// <summary>How a sheet was understood and which of its pictures carry a hat.</summary>
    internal sealed class Fit
    {
        internal int Tall, Columns, Eyes;
        internal BodyPose[] Poses = Array.Empty<BodyPose>();
        internal bool[] Hatted = Array.Empty<bool>();
    }

    /// <summary>One villager with something of yours on.</summary>
    private sealed class Dressed
    {
        internal int Stamp;
        internal Outfit Outfit = new(null, null, null, null);
        internal string Base = string.Empty;
        internal readonly HashSet<string> Others = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, Fit> Fits = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Their walking pictures as they were before anything was put on, by the name of the sheet.</summary>
        internal readonly Dictionary<string, Color[]> Bare = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether one of the pictures of this villager is being asked for: their own sheet, or that of a season or a place.</summary>
        internal bool Wears(string asset)
            => asset.StartsWith(Base, StringComparison.OrdinalIgnoreCase) && (asset.Length == Base.Length || asset[Base.Length] == '_') || Others.Contains(asset);
    }

    public sealed class WardrobeNote
    {
        public string Who { get; set; } = string.Empty;
    }

    private static IModHelper _helper = null!;
    private static IMonitor _monitor = null!;
    private static readonly Dictionary<string, Dressed> Worn = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, BodyMap?> Maps = new(StringComparer.Ordinal);
    private static readonly List<string> Seen = new();

    /// <summary>How the sprites write a name (Characters\Leah) and how the assets do (Characters/Leah).</summary>
    private static readonly Dictionary<string, string> Plain = new(StringComparer.Ordinal);

    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        BodyLooks.Load(helper, monitor);
        TogetherPost.On<WardrobeNote>(Note, static (_, _) => _recheckIn = 2);
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.GameLoop.SaveLoaded += static (_, _) => Refresh();
        helper.Events.GameLoop.DayStarted += static (_, _) => Refresh();
        helper.Events.GameLoop.ReturnedToTitle += static (_, _) => Forget();
        WardrobeCommands.Register(helper, monitor);
    }

    private static int _recheckIn;

    /// <summary>Another player may have dressed somebody: looked at twice a second, it costs nothing when nothing changed.</summary>
    internal static void Tick(uint ticks)
    {
        if (_recheckIn > 0 && --_recheckIn == 0 || ticks % 30 == 0)
            Refresh();
    }

    // ------------------------------------------------------------------ who can wear what
    /// <summary>Whether somebody can wear clothes of ours, and whether a hat is all they can.</summary>
    internal static bool CanWear(NPC? who, out bool onlyHats)
    {
        onlyHats = false;
        if (who == null || !BodyLooks.IsReady || !who.IsVillager || who.Age == NPC.child || GrownChildRegistryService.Instance.IsPlayerChildNpcName(who.Name))
            return false;
        if (OnlyHats.ContainsKey(who.Name))
        {
            onlyHats = true;
            return true;
        }
        return who.GetData() is { } data && data.Size is { X: 16, Y: 32 };
    }

    /// <summary>The same by name: a guest only has at hand the neighbours of the map they are in.</summary>
    internal static bool CanWear(string who, out bool onlyHats)
    {
        onlyHats = OnlyHats.ContainsKey(who);
        return BodyLooks.IsReady && !GrownChildRegistryService.Instance.IsPlayerChildNpcName(who) && NPC.TryGetData(who, out CharacterData data)
            && data.Age != NpcAge.Child && (onlyHats || data.Size is { X: 16, Y: 32 });
    }

    private static Inventory? ShelfOf(string who, bool create = false)
    {
        FarmerTeam? team = Game1.player?.team;
        if (team == null)
            return null;
        if (create)
            return team.GetOrCreateGlobalInventory(Shelf + who);
        return team.globalInventories.TryGetValue(Shelf + who, out Inventory shelf) ? shelf : null;
    }

    /// <summary>What somebody has on in one place, or nothing.</summary>
    internal static Item? Wearing(string who, WearSlot slot)
    {
        Inventory? shelf = ShelfOf(who);
        if (shelf == null)
            return null;
        foreach (Item? item in shelf)
        {
            if (item != null && Garments.SlotOf(item) == slot)
                return item;
        }
        return null;
    }

    internal static bool IsDressed(string who) => Worn.ContainsKey(who);

    /// <summary>Puts a garment on somebody. Returns what they had in its place.</summary>
    internal static Item? PutOn(string who, Item item, bool tell = true)
    {
        if (Garments.SlotOf(item) is not { } slot || ShelfOf(who, create: true) is not { } shelf)
            return item;
        Item? before = TakeOff(who, slot, tell: false);
        shelf.Add(item);
        CraftsModule.Registry?.Share(item.ItemId);
        if (tell)
            Tell(who);
        return before;
    }

    /// <summary>Takes a garment off somebody and returns it.</summary>
    internal static Item? TakeOff(string who, WearSlot slot, bool tell = true)
    {
        Item? item = Wearing(who, slot);
        if (item == null)
            return null;
        ShelfOf(who)!.Remove(item);
        if (tell)
            Tell(who);
        return item;
    }

    private static void Tell(string who)
    {
        Refresh();
        TogetherPost.Send(Note, new WardrobeNote { Who = who });
    }

    /// <summary>Several of them have changed at once, without a word for each.</summary>
    internal static void Announce() => Tell(string.Empty);

    // ------------------------------------------------------------------ keeping the pictures up to date
    private static void Refresh()
    {
        FarmerTeam? team = Game1.player?.team;
        if (!Context.IsWorldReady || team == null)
            return;
        if (Worn.Count == 0 && team.globalInventories.Length == 0)
            return;

        Seen.Clear();
        foreach (string key in team.globalInventories.Keys)
        {
            if (!key.StartsWith(Shelf, StringComparison.Ordinal) || !ModEntry.Config.EnableMod || !TogetherOptions.Current.CompanionClothes)
                continue;                           // what they had stays folded on its shelf
            string who = key[Shelf.Length..];
            Item? hat = Wearing(who, WearSlot.Hat), shirt = Wearing(who, WearSlot.Shirt), pants = Wearing(who, WearSlot.Pants), boots = Wearing(who, WearSlot.Boots);
            if (hat == null && shirt == null && pants == null && boots == null)
                continue;
            Seen.Add(who);
            int stamp = HashCode.Combine(StampOf(hat), StampOf(shirt), StampOf(pants), StampOf(boots));
            if (Worn.TryGetValue(who, out Dressed? now) && now.Stamp == stamp)
                continue;
            try
            {
                Dressed dressed = NewDressed(who);
                dressed.Stamp = stamp;
                dressed.Outfit = Garments.Cut(_helper, hat, shirt, pants, boots);
                Worn[who] = dressed;
                Repaint(dressed);
            }
            catch (Exception ex)
            {
                _monitor.LogOnce($"The clothes of {who} could not be put on: {ex.Message}", LogLevel.Warn);
            }
        }

        if (Worn.Count == Seen.Count)
            return;
        var bare = new List<string>();
        foreach (string who in Worn.Keys)
        {
            if (!Seen.Contains(who))
                bare.Add(who);
        }
        foreach (string who in bare)
        {
            Dressed dressed = Worn[who];
            Worn.Remove(who);
            Repaint(dressed);
        }
    }

    private static int StampOf(Item? item) => item switch
    {
        null => 0,
        Clothing clothing => HashCode.Combine(item.QualifiedItemId, clothing.clothesColor.Value.PackedValue, clothing.isPrismatic.Value, ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId).IsErrorItem),
        Boots boots => HashCode.Combine(item.QualifiedItemId, boots.indexInColorSheet.Value, ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId).IsErrorItem),
        _ => HashCode.Combine(item.QualifiedItemId, ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId).IsErrorItem),
    };

    private static Dressed NewDressed(string who)
    {
        var dressed = new Dressed { Base = "Characters/" + NPC.getTextureNameForCharacter(who).Replace('\\', '/') };
        if (NPC.TryGetData(who, out CharacterData data) && data.Appearance != null)
        {
            foreach (CharacterAppearanceData look in data.Appearance)
            {
                if (!string.IsNullOrEmpty(look?.Sprite))
                    dressed.Others.Add(look.Sprite.Replace('\\', '/'));
            }
        }
        return dressed;
    }

    /// <summary>Has the game read the pictures of somebody again; it copies them over the ones it is using.</summary>
    private static void Repaint(Dressed dressed)
        => _helper.GameContent.InvalidateCache(asset => asset.DataType == typeof(Texture2D) && dressed.Wears(asset.NameWithoutLocale.BaseName));

    private static void Forget()
    {
        if (Worn.Count == 0)
            return;
        var all = new List<Dressed>(Worn.Values);
        Worn.Clear();
        Maps.Clear();
        foreach (Dressed dressed in all)
            Repaint(dressed);
    }

    // ------------------------------------------------------------------ painting
    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (Worn.Count == 0 || e.DataType != typeof(Texture2D) || !e.NameWithoutLocale.StartsWith("Characters/") && !e.NameWithoutLocale.StartsWith("Mods/"))
            return;
        string name = e.NameWithoutLocale.BaseName;
        foreach (var (who, dressed) in Worn)
        {
            if (!dressed.Wears(name))
                continue;
            e.Edit(asset => Paint(asset.AsImage(), who, dressed, name), AssetEditPriority.Late + 100);
            return;
        }
    }

    private static void Paint(IAssetDataForImage image, string who, Dressed dressed, string name)
    {
        Texture2D sheet = image.Data;
        Color[] pixels = new Color[sheet.Width * sheet.Height];
        sheet.GetData(pixels);
        Color[] painted;
        if (Walk(pixels, sheet.Width, sheet.Height, OnlyHats.ContainsKey(who) ? 24 : BodyMap.Tall) is { } walk)
            dressed.Bare[name] = walk;
        if (OnlyHats.TryGetValue(who, out int eyes))
        {
            if (dressed.Outfit.Hat == null)
                return;
            dressed.Fits[name] = PutLittleHat(pixels, sheet.Width, sheet.Height, eyes, dressed.Outfit.Hat);
            painted = pixels;
        }
        else
        {
            if (MapOf(who, name, pixels, sheet.Width, sheet.Height) is not { } map)
                return;
            painted = Tailor.Dress(pixels, map, dressed.Outfit, onlyHat: name.EndsWith("_Beach", StringComparison.OrdinalIgnoreCase), out bool[] hatted);
            dressed.Fits[name] = new Fit { Tall = BodyMap.Tall, Columns = map.Columns, Eyes = map.Size.Eyes, Poses = map.Poses, Hatted = hatted };
        }
        sheet.SetData(painted);
    }

    /// <summary>A sheet is studied once; changing clothes only paints it again.</summary>
    private static BodyMap? MapOf(string who, string name, Color[] pixels, int width, int height)
    {
        if (!Tailor.HasLegs)
        {
            Texture2D farmer = _helper.GameContent.Load<Texture2D>("Characters/Farmer/farmer_base");
            Color[] all = new Color[farmer.Width * farmer.Height];
            farmer.GetData(all);
            Tailor.LearnLegs(all, farmer.Width);
        }

        var hash = new HashCode();
        for (int i = 0; i < pixels.Length; i += 3)
            hash.Add(pixels[i].PackedValue);
        string key = $"{who}|{name}|{width}x{height}|{hash.ToHashCode()}";
        if (!Maps.TryGetValue(key, out BodyMap? map))
        {
            map = BodyMap.Of(who, pixels, width, height);
            Maps[key] = map;
            if (map == null)
                _monitor.LogOnce($"The picture {name} could not be understood: {who} keeps their own clothes in it.", LogLevel.Trace);
        }
        return map;
    }

    /// <summary>Krobus and the Dwarf: pictures 24 tall, and a head that goes up and down as they walk.</summary>
    private static Fit PutLittleHat(Color[] pixels, int width, int height, int eyes, HatCut hat)
    {
        const int tall = 24;
        int columns = width / 16, frames = columns * (height / tall);
        var fit = new Fit { Tall = tall, Columns = columns, Eyes = eyes, Poses = new BodyPose[frames], Hatted = new bool[frames] };
        Color[] bare = (Color[])pixels.Clone();
        int At(int frame, int x, int y) => (frame / columns * tall + y) * width + frame % columns * 16 + x;
        for (int frame = 0; frame < frames; frame++)
        {
            int best = 0;
            BodyPose pose = default;
            for (int side = 0; side < 4; side++)
            {
                if (frame < 16 && side != frame / 4 || side * 4 >= frames)
                    continue;
                for (int dy = -3; dy <= 4; dy++)
                {
                    int same = 0;
                    for (int y = 0; y < eyes + 4; y++)
                    {
                        for (int x = 0; x < 16 && y + dy is >= 0 and < tall; x++)
                        {
                            Color a = bare[At(side * 4, x, y)];
                            same += a.A > 0 && a.PackedValue == bare[At(frame, x, y + dy)].PackedValue ? 1 : 0;
                        }
                    }
                    if (same <= best)
                        continue;
                    best = same;
                    pose = new BodyPose(side, 0, dy, true);
                }
            }

            fit.Poses[frame] = pose;
            if (best < 24)
                continue;
            fit.Hatted[frame] = true;
            int at = frame;
            Tailor.Wear(hat, pose.Side, Tailor.HatCorner(eyes, 0, pose.Dy), 16, tall, eyes - 1 + pose.Dy, (x, y) => At(at, x, y), pixels);
        }
        return fit;
    }

    // ------------------------------------------------------------------ somebody who only tries something on
    /// <summary>The sixteen walking pictures of a sheet, four to a row, or nothing when it does not have them.</summary>
    private static Color[]? Walk(Color[] pixels, int width, int height, int tall)
    {
        int columns = width / 16;
        if (columns == 0 || columns * (height / tall) < BodyMap.Walking)
            return null;
        Color[] walk = new Color[64 * tall * 4];
        for (int frame = 0; frame < BodyMap.Walking; frame++)
        {
            for (int y = 0; y < tall; y++)
                Array.Copy(pixels, (frame / columns * tall + y) * width + frame % columns * 16, walk, (frame / 4 * tall + y) * 64 + frame % 4 * 16, 16);
        }
        return walk;
    }

    /// <summary>The walking pictures of somebody in their own clothes: what they have put on is not there.</summary>
    internal static Color[]? Bare(NPC who, out int tall)
    {
        tall = OnlyHats.ContainsKey(who.Name) ? 24 : BodyMap.Tall;
        string? name = DayClothes(who) ?? who.Sprite?.loadedTexture;
        if (name == null || who.Sprite!.SpriteWidth != 16 || who.Sprite.SpriteHeight != tall)
            return null;
        Texture2D sheet = Game1.content.Load<Texture2D>(name);
        if (Worn.TryGetValue(who.Name, out Dressed? dressed) && dressed.Bare.TryGetValue(name.Replace('\\', '/'), out Color[]? walk))
            return walk;
        Color[] pixels = new Color[sheet.Width * sheet.Height];
        sheet.GetData(pixels);
        return Walk(pixels, sheet.Width, sheet.Height, tall);
    }

    /// <summary>Dresses the walking pictures of somebody, on paper only.</summary>
    internal static Color[] TryOn(string who, Color[] bare, int tall, Outfit outfit, out Fit? fit)
    {
        Color[] pixels = (Color[])bare.Clone();
        fit = null;
        if (OnlyHats.TryGetValue(who, out int eyes))
        {
            if (outfit.Hat != null)
                fit = PutLittleHat(pixels, 64, tall * 4, eyes, outfit.Hat);
            return pixels;
        }
        if (MapOf(who, "walk", pixels, 64, tall * 4) is not { } map)
            return pixels;
        Color[] painted = Tailor.Dress(pixels, map, outfit, onlyHat: false, out bool[] hatted);
        fit = new Fit { Tall = tall, Columns = map.Columns, Eyes = map.Size.Eyes, Poses = map.Poses, Hatted = hatted };
        return painted;
    }

    /// <summary>The clothes somebody has on right now, with one more piece in its place.</summary>
    internal static Outfit With(string who, Item piece)
    {
        WearSlot? its = Garments.SlotOf(piece);
        Item? On(WearSlot slot) => its == slot ? piece : Wearing(who, slot);
        return Garments.Cut(_helper, On(WearSlot.Hat), On(WearSlot.Shirt), On(WearSlot.Pants), On(WearSlot.Boots));
    }

    // ------------------------------------------------------------------ what sticks out of the picture
    /// <summary>
    /// A villager is 16 pixels wide and a hat 20: the brim and the crown that do not fit in their pictures are drawn here,
    /// at the same place and in the same order as the villager.
    /// </summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        if (Worn.Count == 0 || place.shouldHideCharacters())
            return;
        if (Game1.eventUp)
        {
            if (Game1.CurrentEvent == null)
                return;
            foreach (NPC actor in Game1.CurrentEvent.actors)
                DrawBrim(b, actor);
            if (!Game1.CurrentEvent.showWorldCharacters)
                return;
        }
        foreach (NPC who in place.characters)
            DrawBrim(b, who);
    }

    private static void DrawBrim(SpriteBatch b, NPC? who)
    {
        if (who == null || who.IsInvisible || !Worn.TryGetValue(who.Name, out Dressed? dressed) || dressed.Outfit.Hat is not { } hat
            || who.swimming.Value || who.Sprite is not { Texture: not null } sprite || !Utility.isOnScreen(who.Position, 128))
            return;
        if (FitOf(dressed, sprite.loadedTexture) is not { } fit || sprite.SourceRect.Width != 16 || sprite.SourceRect.Height != fit.Tall)
            return;
        Vector2 at = who.getLocalPosition(Game1.viewport) + new Vector2(who.GetSpriteWidthForPositioning() * 2, who.GetBoundingBox().Height / 2);
        bool isTurned = who.flip || sprite.CurrentAnimation != null && sprite.currentAnimationIndex < sprite.CurrentAnimation.Count && sprite.CurrentAnimation[sprite.currentAnimationIndex].flip;
        float depth = Math.Max(0f, who.drawOnTop ? .991f : who.StandingPixel.Y / 10000f) + .000001f;
        DrawBrim(b, hat, fit, sprite.SourceRect, at, who.rotation, new Vector2(sprite.SpriteWidth / 2, sprite.SpriteHeight * 3f / 4f), Math.Max(.2f, who.scale.Value) * 4f, isTurned, Color.White, depth);
    }

    private static Fit? FitOf(Dressed dressed, string? loaded)
    {
        if (loaded == null)
            return null;
        if (!Plain.TryGetValue(loaded, out string? name))
            Plain[loaded] = name = loaded.Replace('\\', '/');
        return dressed.Fits.GetValueOrDefault(name);
    }

    /// <summary>The three pieces of a hat that fall outside a picture (left, right and above), turned and scaled with it.</summary>
    internal static void DrawBrim(SpriteBatch b, HatCut hat, Fit fit, Rectangle source, Vector2 at, float rotation, Vector2 origin, float scale, bool isTurned, Color tint, float depth)
    {
        int frame = source.Y / fit.Tall * fit.Columns + source.X / 16;
        if (frame < 0 || frame >= fit.Hatted.Length || !fit.Hatted[frame])
            return;
        BodyPose pose = fit.Poses[frame];
        Point corner = Tailor.HatCorner(fit.Eyes, pose.Dx, pose.Dy);
        Rectangle sheet = hat.Sources[pose.Side];
        Piece(0, 0, -corner.X, 20);
        Piece(16 - corner.X, 0, 20, 20);
        Piece(Math.Max(0, -corner.X), 0, Math.Min(20, 16 - corner.X), -corner.Y);

        void Piece(int left, int top, int right, int bottom)
        {
            int wide = Math.Min(20, right) - left, tall = Math.Min(20, bottom) - top;
            if (left < 0 || wide <= 0 || tall <= 0)
                return;
            int x = corner.X + left, y = corner.Y + top;
            var pivot = new Vector2(isTurned ? x + wide - (16 - origin.X) : origin.X - x, origin.Y - y);
            b.Draw(hat.Sheet, at, new Rectangle(sheet.X + left, sheet.Y + top, wide, tall), tint, rotation, pivot, scale, isTurned ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);
        }
    }

    /// <summary>Draws somebody standing or walking in a menu, whole, with the hat they wear. <paramref name="at"/> is the corner of their picture.</summary>
    /// <param name="sheet">Another of their sheets, instead of the one they walk with (see <see cref="DayClothes"/>).</param>
    internal static void DrawInMenu(SpriteBatch b, NPC who, Rectangle source, Vector2 at, float scale, Color tint, float depth = .9f, string? sheet = null)
    {
        Texture2D? texture = sheet != null ? Game1.content.Load<Texture2D>(sheet) : who.Sprite?.Texture;
        if (texture == null)
            return;
        b.Draw(texture, at, source, tint, 0f, Vector2.Zero, scale, SpriteEffects.None, depth);
        if (Worn.TryGetValue(who.Name, out Dressed? dressed) && dressed.Outfit.Hat is { } hat && FitOf(dressed, sheet ?? who.Sprite!.loadedTexture) is { } fit)
            DrawBrim(b, hat, fit, source, at, 0f, Vector2.Zero, scale, false, tint, depth);
    }

    /// <summary>The sheet somebody walks with, or the one of their own clothes while they are in a bathing suit.</summary>
    internal static string? DayClothes(NPC who)
    {
        string? now = who.Sprite?.loadedTexture;
        if (now == null || !now.EndsWith("_Beach", StringComparison.OrdinalIgnoreCase))
            return null;
        string own = now[..^"_Beach".Length], winter = own + "_Winter";
        return Game1.season == Season.Winter && Game1.content.DoesAssetExist<Texture2D>(winter) ? winter : own;
    }

    private static readonly Dictionary<string, Texture2D> Paintings = new(StringComparer.Ordinal);

    /// <summary>A painting of this mod. It is read from the disk once: the loader itself reads the file again at every call.</summary>
    internal static Texture2D Art(string path)
    {
        if (!Paintings.TryGetValue(path, out Texture2D? painting) || painting.IsDisposed)
            Paintings[path] = painting = _helper.ModContent.Load<Texture2D>(path);
        return painting;
    }
}
