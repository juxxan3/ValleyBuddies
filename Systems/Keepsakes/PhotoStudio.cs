using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Keepsakes;

/// <summary>
/// The photo with whoever walks with the player. Everybody gathers, turns to the camera, the view moves in, and what
/// the game has just drawn (the people, the place, the light of that hour) becomes a photo of the album and a framed
/// picture to hang on a wall.
///
/// - The picture is read from the image the game already drew for the world, without the HUD. Nothing is drawn twice.
/// - Each photo lives in the mod data of the player who took it, so it travels with the save and reaches every player
///   online. There are <see cref="Slots"/> places in the album, shared by the whole farm.
/// - The frames are furniture entries of Data/Furniture whose picture is painted here. The game gets a new texture each
///   time it asks for one and may do what it wants with it.
/// - No Harmony patch. The player's own inventory and mod data are the only things written away from the host;
///   turning the companions to the camera and their little jump happen on the host only.
/// </summary>
public static class PhotoStudio
{
    public const int Slots = 24, WideWidth = 144, WideHeight = 96, FrameSide = 48, CopyPrice = 150;
    public const string ItemPrefix = "juxxan.valleybuddies_Photo_";
    private const string TexturePrefix = "Mods/juxxan.valleybuddies/Photos/";
    private const string DataPrefix = "juxxan.valleybuddies/Photo.";
    private const string GiftPrefix = "juxxan.valleybuddies/PhotoGiven/", HurtPrefix = "juxxan.valleybuddies/PhotoHurt/";
    private const int Border = 4, FrameLeft = 1, FrameTop = 2, FrameWide = 46, FrameTall = 42;
    private const int InsideWide = FrameWide - Border * 2, InsideTall = FrameTall - Border * 2;
    private const float GatherReach = 10f, CloseEnough = 2.6f;
    private const double GatherMs = 3800, GiveUpMs = 9000;
    private const int ZoomTicks = 26, HoldTicks = 12, AfterTicks = 22;

    /// <summary>One photo of the album.</summary>
    public sealed record Photo(int Slot, long OwnerId, string OwnerName, int Day, string Place, string[] People, int CenterX, int CenterY, int Span, string Raw);

    private enum Stage { Gather, MoveIn, Hold, Shoot, MoveOut }

    private sealed class Session
    {
        public Stage Stage;
        public double StartMs;
        public int Ticks;
        public string Place = string.Empty;
        public string Nearest = string.Empty;
        public float BaseZoom, TargetZoom;
        public int Hand, EmptyHand;
        public bool Taken;
    }

    private sealed class Built
    {
        public string Raw = string.Empty;
        public Texture2D? Wide;
    }

    private static readonly PerScreen<Session?> Current = new();
    private static readonly Dictionary<int, Built> Pictures = new();
    private static readonly ValleyAgencyApi Api = new();

    /// <summary>
    /// What every frame shows now, as colours and never as a texture. A texture handed over in AssetRequested belongs to
    /// the game from then on, and it throws it away whenever the images are loaded again: because another mod empties
    /// the cache, or on every return to the title in any language but English. One kept here and handed over twice
    /// would be thrown away while it hangs on a wall, and the game would stop.
    /// </summary>
    private static readonly Color[]?[] Frames = new Color[]?[Slots + 1];
    private static IModHelper? _helper;
    private static IMonitor? _monitor;

    public static bool Busy => Current.Value != null;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Furniture");
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.Saving += (_, _) => CancelAll();
        helper.Events.GameLoop.DayEnding += (_, _) => CancelAll();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) =>
        {
            CancelAll();
            ForgetPictures();
        };
        helper.Events.Player.Warped += (_, e) =>
        {
            if (e.IsLocalPlayer)
                Cancel();
        };
        helper.Events.Input.ButtonPressed += OnButtonPressed;
    }

    // ------------------------------------------------------------------ data

    public static string ItemId(int slot) => ItemPrefix + slot.ToString("00");

    private static string TextureName(int slot) => TexturePrefix + slot.ToString("00");

    private static string DataKey(int slot) => DataPrefix + slot.ToString("00");

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo("Data/Furniture"))
        {
            e.Edit(asset =>
            {
                IDictionary<string, string> data = asset.AsDictionary<string, string>().Data;
                string name = I18n.Get("keepsake.photo.name").Replace('/', '-');
                for (int slot = 1; slot <= Slots; slot++)
                    data[ItemId(slot)] = $"{ItemId(slot)}/painting/3 3/3 3/1/0/-1/{name}/0/{TextureName(slot).Replace('/', '\\')}/true";
            });
            return;
        }

        if (!e.NameWithoutLocale.StartsWith(TexturePrefix))
            return;
        for (int slot = 1; slot <= Slots; slot++)
        {
            if (!e.NameWithoutLocale.IsEquivalentTo(TextureName(slot)))
                continue;
            int which = slot;
            // A new texture every time it is asked for, never one that is kept (see Frames).
            e.LoadFrom(() => CraftRegistry.ToTexture(FrameOf(which), FrameSide, FrameSide), AssetLoadPriority.Exclusive);
            return;
        }
    }

    /// <summary>Every photo of the farm, oldest first.</summary>
    public static List<Photo> All()
    {
        var list = new List<Photo>();
        if (!Context.IsWorldReady)
            return list;
        foreach (Farmer farmer in Game1.getAllFarmers())
        {
            for (int slot = 1; slot <= Slots; slot++)
            {
                if (farmer.modData.TryGetValue(DataKey(slot), out string? raw) && Parse(slot, farmer, raw) is Photo photo && list.All(other => other.Slot != slot))
                    list.Add(photo);
            }
        }

        list.Sort((a, b) => a.Day != b.Day ? a.Day.CompareTo(b.Day) : a.Slot.CompareTo(b.Slot));
        return list;
    }

    private static Photo? Parse(int slot, Farmer owner, string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return null;
        string[] parts = raw.Split('|');
        if (parts.Length != 5 || !int.TryParse(parts[0], out int day))
            return null;
        string[] center = parts[3].Split(',');
        int x = WideWidth / 2, y = WideHeight / 2;
        int span = 32;
        if (center.Length >= 2)
        {
            int.TryParse(center[0], out x);
            int.TryParse(center[1], out y);
            if (center.Length > 2)
                int.TryParse(center[2], out span);
        }

        return new Photo(slot, owner.UniqueMultiplayerID, owner.Name, day, parts[1], parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries), x, y, span, raw);
    }

    /// <summary>The big picture of a photo for the album, or null while it is not built yet.</summary>
    public static Texture2D? WideOf(int slot) => Pictures.TryGetValue(slot, out Built? built) ? built.Wide : null;

    /// <summary>Throws a photo of this player away. The frames already hanging go blank.</summary>
    public static void Discard(Farmer me, int slot)
    {
        me.modData.Remove(DataKey(slot));
    }

    private static int FreeSlot()
    {
        var used = new HashSet<int>(All().Select(photo => photo.Slot));
        for (int slot = 1; slot <= Slots; slot++)
        {
            if (!used.Contains(slot))
                return slot;
        }

        return 0;
    }

    // ------------------------------------------------------------------ pictures, built on the game's thread

    private static void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        if (e.IsMultipleOf(30))
            Refresh();
        if (Current.Value != null)
            Step(Current.Value);
    }

    /// <summary>Builds the pictures that are new or changed and lets go of the ones that are gone.</summary>
    private static void Refresh()
    {
        var seen = new Dictionary<int, Photo>();
        foreach (Photo photo in All())
            seen[photo.Slot] = photo;
        bool changed = false;
        for (int slot = 1; slot <= Slots; slot++)
        {
            seen.TryGetValue(slot, out Photo? photo);
            Pictures.TryGetValue(slot, out Built? built);
            if (ReferenceEquals(photo?.Raw, built?.Raw))
                continue;
            if (photo != null && built != null && built.Raw == photo.Raw)
            {
                // Same photo in a new string (the game sent it again): keep the picture, remember the string.
                built.Raw = photo.Raw;
                continue;
            }

            if (built != null)
            {
                built.Wide?.Dispose();
                Pictures.Remove(slot);
            }

            if (photo != null)
                Build(photo);
            else
                Frames[slot] = null;
            changed = true;
        }

        if (changed)
            HangAgain();
    }

    private static void Build(Photo photo)
    {
        try
        {
            string png = photo.Raw[(photo.Raw.LastIndexOf('|') + 1)..];
            using var stream = new MemoryStream(Convert.FromBase64String(png));
            Texture2D wide = Texture2D.FromStream(Game1.graphics.GraphicsDevice, stream);
            Color[] pixels = Utilities.Pixels.Read<Color>(wide);
            Pictures[photo.Slot] = new Built { Raw = photo.Raw, Wide = wide };
            Frames[photo.Slot] = PaintFrame(photo.Slot, pixels, wide.Width, wide.Height, photo.CenterX, photo.CenterY, photo.Span);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[Photo] Photo {photo.Slot} could not be read: {ex.Message}", LogLevel.Warn);
            Pictures[photo.Slot] = new Built { Raw = photo.Raw };
            Frames[photo.Slot] = null;
        }
    }

    /// <summary>Back at the title: the big pictures go, and every frame is empty again for the next save.</summary>
    private static void ForgetPictures()
    {
        foreach (Built built in Pictures.Values)
            built.Wide?.Dispose();
        Pictures.Clear();
        Array.Clear(Frames);
        HangAgain();
    }

    /// <summary>
    /// The game loads the framed pictures again. It copies the new ones over the textures it already has, so a frame on a
    /// wall changes where it hangs and nothing has to be told that it did.
    /// </summary>
    private static void HangAgain()
        => _helper?.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.StartsWith(TexturePrefix));

    /// <summary>What a frame shows now: its photo, or an empty frame while it has none.</summary>
    private static Color[] FrameOf(int slot) => Frames[slot] ??= PaintFrame(slot, null, 0, 0);

    /// <summary>
    /// The framed picture, 48 by 48: a wooden frame, a thin dark line, the people in the middle and a small brass plate.
    /// One or two people keep every pixel as the game drew it; a bigger group is taken from further away.
    /// </summary>
    private static Color[] PaintFrame(int slot, Color[]? wide, int width, int height, int centerX = 0, int centerY = 0, int span = 32)
    {
        (Color dark, Color mid, Color light) = (slot % 3) switch
        {
            1 => (new Color(74, 44, 26), new Color(133, 84, 46), new Color(186, 128, 74)),
            2 => (new Color(52, 30, 30), new Color(98, 56, 48), new Color(146, 92, 72)),
            _ => (new Color(86, 62, 40), new Color(160, 118, 72), new Color(214, 174, 116)),
        };
        // The frame does not fill the three tiles: the wall shows around it, and a little more below, as if it hung.
        var pixels = new Color[FrameSide * FrameSide];
        for (int y = 0; y < FrameTall; y++)
        {
            for (int x = 0; x < FrameWide; x++)
            {
                int edge = Math.Min(Math.Min(x, y), Math.Min(FrameWide - 1 - x, FrameTall - 1 - y));
                bool lit = edge == y || edge == x && y < FrameTall - 1 - x;
                pixels[(FrameTop + y) * FrameSide + FrameLeft + x] = edge switch
                {
                    0 => dark,
                    1 => lit ? light : mid,
                    2 => mid,
                    3 => dark,
                    _ => new Color(232, 222, 200),
                };
            }
        }

        if (wide != null && width > 0 && height > 0)
        {
            // One or two people keep the size the game drew them; a wider group is taken from further away, whole.
            int cropWide = Math.Clamp(Math.Max(InsideWide, span + 10), InsideWide, Math.Min(width, height * InsideWide / InsideTall));
            int cropTall = cropWide * InsideTall / InsideWide;
            int left = Math.Clamp(centerX - cropWide / 2, 0, width - cropWide), top = Math.Clamp(centerY - cropTall / 2, 0, height - cropTall);
            for (int y = 0; y < InsideTall; y++)
            {
                for (int x = 0; x < InsideWide; x++)
                {
                    // Each pixel of the frame is the average of the part of the photo it covers (one pixel when nothing shrinks).
                    int x0 = left + x * cropWide / InsideWide, x1 = Math.Max(x0 + 1, left + (x + 1) * cropWide / InsideWide);
                    int y0 = top + y * cropTall / InsideTall, y1 = Math.Max(y0 + 1, top + (y + 1) * cropTall / InsideTall);
                    int r = 0, g = 0, b = 0, n = 0;
                    for (int sy = y0; sy < y1; sy++)
                    {
                        for (int sx = x0; sx < x1; sx++)
                        {
                            Color c = wide[sy * width + sx];
                            r += c.R;
                            g += c.G;
                            b += c.B;
                            n++;
                        }
                    }

                    pixels[(FrameTop + Border + y) * FrameSide + FrameLeft + Border + x] = new Color(r / n, g / n, b / n);
                }
            }
        }

        // The brass plate, on the lower side of the frame
        for (int x = FrameSide / 2 - 4; x < FrameSide / 2 + 4; x++)
        {
            pixels[(FrameTop + FrameTall - 3) * FrameSide + x] = new Color(236, 196, 92);
            pixels[(FrameTop + FrameTall - 2) * FrameSide + x] = new Color(170, 124, 44);
        }

        return pixels;
    }

    // ------------------------------------------------------------------ taking the photo

    /// <summary>Starts a photo of this player with the companions around. False when it cannot start (then nothing has changed).</summary>
    public static bool Shoot(Farmer me, NPC nearest)
    {
        if (!Context.IsWorldReady || Current.Value != null || !ReferenceEquals(me, Game1.player) || me.currentLocation == null || Game1.eventUp || me.isRidingHorse())
            return false;
        if (FreeSlot() == 0)
        {
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.photo.hud.full")) { noIcon = true });
            return true;
        }

        var session = new Session
        {
            Stage = Stage.Gather,
            StartMs = NowMs(),
            Place = me.currentLocation.NameOrUniqueName,
            Nearest = nearest.Name,
            BaseZoom = Game1.options.desiredBaseZoomLevel,
            Hand = me.CurrentToolIndex,
        };
        // Nobody poses with the camera over their head: for the photo the hand goes to an empty place of the bag.
        session.EmptyHand = EmptyPlace(me);

        // The view moves in, but never so far that the photo no longer fits on the screen. It never rests on exactly 1:
        // at that zoom the game draws straight to the window and there is no finished image of the world to read.
        Rectangle window = Game1.game1.Window.ClientBounds;
        float fits = Math.Min(window.Width / (WideWidth * 4f + 96f), window.Height / (WideHeight * 4f + 96f));
        session.TargetZoom = Math.Max(session.BaseZoom, Math.Min(session.BaseZoom * 1.45f, fits));
        if (Math.Abs(session.TargetZoom - 1f) < .015f)
            session.TargetZoom = 1.02f;
        Current.Value = session;

        me.Halt();
        me.CanMove = false;
        me.CurrentToolIndex = session.EmptyHand;
        bool someoneFar = false;
        foreach (NPC npc in KeepsakesModule.MyCompanionsHere(me, GatherReach))
        {
            if (Vector2.Distance(npc.Tile, me.Tile) > CloseEnough)
            {
                someoneFar = true;
                Api.TryEnqueueBuiltInJob(npc.Name, nameof(JobKind.ComeHere), me);
            }
        }

        if (someoneFar)
            Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.photo.hud.gather")) { noIcon = true });
        else
            Advance(session, Stage.MoveIn);
        return true;
    }

    /// <summary>A place of the bag with nothing in it; with a full bag, the place after the last one, where there is never anything.</summary>
    private static int EmptyPlace(Farmer me)
    {
        for (int i = 0; i < me.Items.Count; i++)
        {
            if (me.Items[i] == null)
                return i;
        }

        return me.Items.Count;
    }

    private static double NowMs() => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private static void Advance(Session session, Stage stage)
    {
        session.Stage = stage;
        session.Ticks = 0;
        if (stage == Stage.MoveIn)
            Game1.playSound("shwip");
    }

    private static void Step(Session session)
    {
        Farmer me = Game1.player;
        if (session.Stage == Stage.Gather && Game1.activeClickableMenu != null && session.Ticks < 120)
        {
            // Asked from a menu that is still closing: wait for it.
            session.Ticks++;
            session.StartMs = NowMs();
            return;
        }

        if (me.currentLocation == null || me.currentLocation.NameOrUniqueName != session.Place || Game1.eventUp || Game1.activeClickableMenu != null
            || NowMs() - session.StartMs > GiveUpMs)
        {
            Cancel();
            return;
        }

        session.Ticks++;
        if (session.Stage != Stage.MoveOut && me.ActiveObject != null)
        {
            // Something landed in the empty hand meanwhile (a snack from a companion, say): find another empty place.
            session.EmptyHand = EmptyPlace(me);
            me.CurrentToolIndex = session.EmptyHand;
        }

        List<NPC> group =KeepsakesModule.MyCompanionsHere(me, GatherReach).ToList();
        switch (session.Stage)
        {
            case Stage.Gather:
                if (group.All(npc => Vector2.Distance(npc.Tile, me.Tile) <= CloseEnough && !npc.isMoving()) || NowMs() - session.StartMs > GatherMs)
                    Advance(session, Stage.MoveIn);
                break;

            case Stage.MoveIn:
                Pose(me, group);
                SetZoom(MathHelper.SmoothStep(session.BaseZoom, session.TargetZoom, Math.Min(1f, session.Ticks / (float)ZoomTicks)));
                if (session.Ticks >= ZoomTicks)
                    Advance(session, Stage.Hold);
                break;

            case Stage.Hold:
                Pose(me, group);
                if (session.Ticks >= HoldTicks)
                    Advance(session, Stage.Shoot);
                break;

            case Stage.Shoot:
                // Between two frames the image of the last one is whole and nobody is drawing on it: the photo is read now.
                TakePicture(session);
                AfterTheShot(session, me, group);
                break;

            case Stage.MoveOut:
                SetZoom(MathHelper.SmoothStep(session.TargetZoom, session.BaseZoom, Math.Min(1f, session.Ticks / (float)AfterTicks)));
                if (session.Ticks >= AfterTicks)
                    Cancel();
                break;
        }
    }

    /// <summary>Everybody still and looking at the camera. The companions are turned by the host only.</summary>
    private static void Pose(Farmer me, List<NPC> group)
    {
        me.Halt();
        if (me.FacingDirection != 2)
            me.faceDirection(2);
        me.IsEmoting = false;
        // Nobody talks over the photo: the bubbles over the heads here are put away (each player sees their own).
        foreach (NPC someone in me.currentLocation.characters)
        {
            someone.clearTextAboveHead();
            someone.IsEmoting = false;
        }

        if (!Context.IsMainPlayer)
            return;
        foreach (NPC npc in group)
        {
            if (Vector2.Distance(npc.Tile, me.Tile) > CloseEnough + 1.5f)
                continue;
            npc.Halt();
            if (npc.FacingDirection != 2)
                npc.faceDirection(2);
        }
    }

    private static void SetZoom(float zoom)
    {
        if (Math.Abs(Game1.options.desiredBaseZoomLevel - zoom) > .0005f)
            Game1.options.desiredBaseZoomLevel = zoom;
    }

    private static void AfterTheShot(Session session, Farmer me, List<NPC> group)
    {
        me.CanMove = true;
        HandBack(session, me);
        me.jumpWithoutSound(6f);
        if (Context.IsMainPlayer)
        {
            foreach (NPC npc in group)
            {
                if (Vector2.Distance(npc.Tile, me.Tile) <= CloseEnough + 1.5f)
                    npc.jumpWithoutSound(5f + Game1.random.Next(3));
            }
        }

        // The flash, the sound, the blush and the line are the companion's own photo moment.
        NPC? nearest = group.FirstOrDefault(npc => npc.Name == session.Nearest) ?? group.FirstOrDefault();
        if (nearest != null)
            Api.TryEnqueueBuiltInJob(nearest.Name, nameof(JobKind.TakePhoto), me);
        else
            Game1.playSound("cameraNoise");
        Advance(session, Stage.MoveOut);
    }

    /// <summary>Puts everything back as it was. Safe to call at any moment.</summary>
    private static void Cancel()
    {
        Session? session = Current.Value;
        if (session == null)
            return;
        Current.Value = null;
        SetZoom(session.BaseZoom);
        if (Context.IsWorldReady && Game1.player != null)
        {
            if (session.Stage != Stage.MoveOut)
            {
                Game1.player.CanMove = true;
                HandBack(session, Game1.player);
            }
        }
    }

    /// <summary>The hand goes back to what it held, unless the player has already picked something else.</summary>
    private static void HandBack(Session session, Farmer me)
    {
        if (me.CurrentToolIndex == session.EmptyHand)
            me.CurrentToolIndex = session.Hand;
    }

    private static void CancelAll()
    {
        foreach (KeyValuePair<int, Session?> pair in Current.GetActiveValues())
        {
            if (pair.Value != null)
                Game1.options.desiredBaseZoomLevel = pair.Value.BaseZoom;
        }

        Cancel();
        Current.ResetAllScreens();
    }

    /// <summary>Reads the photo from the image of the world the game drew in the last frame, and keeps it.</summary>
    private static void TakePicture(Session session)
    {
        if (session.Taken)
            return;
        session.Taken = true;
        try
        {
            Farmer me = Game1.player;
            List<NPC> group = KeepsakesModule.MyCompanionsHere(me, GatherReach).Where(npc => Vector2.Distance(npc.Tile, me.Tile) <= CloseEnough + 1.5f).ToList();
            Texture2D? world = Game1.game1.ShouldDrawOnBuffer() ? Game1.game1.screen : null;
            if (world == null || world.IsDisposed)
            {
                _monitor?.Log("[Photo] The game had no finished image of the world this frame; no photo was kept.", LogLevel.Debug);
                return;
            }

            // The middle of the group, in the world: bodies stand one tile above the tile of their feet.
            float minX = me.Position.X, maxX = me.Position.X, sumY = me.Position.Y;
            foreach (NPC npc in group)
            {
                minX = Math.Min(minX, npc.Position.X);
                maxX = Math.Max(maxX, npc.Position.X);
                sumY += npc.Position.Y;
            }

            var middle = new Vector2((minX + maxX) / 2f + 32f, sumY / (group.Count + 1) - 8f);
            Color[]? wide = ReadWide(world, middle, out int centerX, out int centerY);
            if (wide == null)
                return;
            Keep(me, group, wide, centerX, centerY, (int)(maxX - minX) / 4 + 16);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[Photo] The photo could not be taken: {ex.Message}", LogLevel.Warn);
        }
    }

    /// <summary>
    /// Reads the photo from the image of the world: one pixel of the photo for every pixel of the game's art (four of the screen),
    /// on the same grid as the tiles so nothing is cut in half. Near the edge of the map the photo slides to stay inside.
    /// </summary>
    private static Color[]? ReadWide(Texture2D world, Vector2 middle, out int centerX, out int centerY)
    {
        centerX = WideWidth / 2;
        centerY = WideHeight / 2;
        Vector2 origin = Game1.GlobalToLocal(Vector2.Zero);
        int leftWorld = (int)Math.Floor((middle.X - WideWidth * 2f) / 4f) * 4, topWorld = (int)Math.Floor((middle.Y - WideHeight * 2f) / 4f) * 4;
        int left = leftWorld + (int)origin.X, top = topWorld + (int)origin.Y;
        int width = WideWidth * 4, height = WideHeight * 4;
        if (world.Width < 64 || world.Height < 64)
            return null;
        int slideX = Math.Clamp(left, 0, Math.Max(0, world.Width - width)) - left, slideY = Math.Clamp(top, 0, Math.Max(0, world.Height - height)) - top;
        slideX = slideX / 4 * 4;
        slideY = slideY / 4 * 4;
        left += slideX;
        top += slideY;
        centerX = Math.Clamp(WideWidth / 2 - slideX / 4, 0, WideWidth - 1);
        centerY = Math.Clamp(WideHeight / 2 - slideY / 4, 0, WideHeight - 1);

        var area = Rectangle.Intersect(new Rectangle(left, top, width, height), new Rectangle(0, 0, world.Width, world.Height));
        if (area.Width < 16 || area.Height < 16)
            return null;
        var read = new Color[area.Width * area.Height];
        world.GetData(0, area, read, 0, read.Length);
        var wide = new Color[WideWidth * WideHeight];
        for (int y = 0; y < WideHeight; y++)
        {
            int sy = Math.Clamp(top + y * 4 + 2 - area.Y, 0, area.Height - 1);
            for (int x = 0; x < WideWidth; x++)
            {
                int sx = Math.Clamp(left + x * 4 + 2 - area.X, 0, area.Width - 1);
                Color c = read[sy * area.Width + sx];
                wide[y * WideWidth + x] = new Color(c.R, c.G, c.B, (byte)255);
            }
        }

        return wide;
    }

    /// <summary>Writes the photo in the player's own data and hands over the frame.</summary>
    private static void Keep(Farmer me, List<NPC> group, Color[] wide, int centerX, int centerY, int span)
    {
        int slot = Save(me, group, wide, new Point(centerX, centerY), span, me.currentLocation.NameOrUniqueName);
        HandOver(me, group, slot == 0 ? Array.Empty<int>() : new[] { slot });
    }

    /// <summary>Whether the album has room for one more.</summary>
    internal static bool HasRoom => FreeSlot() != 0;

    /// <summary>Writes a photo in the player's own data.</summary>
    /// <param name="middle">Where the people are in it, and <paramref name="span"/> how wide they are together.</param>
    /// <returns>Its place in the album, or zero when there is no room for it.</returns>
    internal static int Save(Farmer me, IReadOnlyCollection<NPC> group, Color[] wide, Point middle, int span, string where)
    {
        int slot = FreeSlot();
        if (slot == 0)
            return 0;
        string png;
        using (var picture = new Texture2D(Game1.graphics.GraphicsDevice, WideWidth, WideHeight))
        using (var stream = new MemoryStream())
        {
            picture.SetData(wide);
            picture.SaveAsPng(stream, WideWidth, WideHeight);
            png = Convert.ToBase64String(stream.ToArray());
        }

        string people = string.Join(",", group.Select(npc => npc.Name).Where(name => !name.Contains(',') && !name.Contains('|')));
        string place = where.Replace('|', ' ');
        me.modData[DataKey(slot)] = $"{Game1.Date.TotalDays}|{place}|{people}|{middle.X},{middle.Y},{span}|{png}";
        Refresh();
        _monitor?.Log($"[Photo] {me.Name} took photo {slot} with [{people}] in {place} ({png.Length} chars)", LogLevel.Trace);
        return slot;
    }

    /// <summary>Whoever is in the photos remembers them, and the player gets a frame of each one. For those taken from the air it waits until they are back on the ground.</summary>
    internal static void HandOver(Farmer me, IReadOnlyCollection<NPC> group, IReadOnlyCollection<int> slots)
    {
        foreach (NPC friend in group)
            Sky.SkyMoments.Tell(me, friend.Name, "photo");
        if (slots.Count == 0)
            return;
        foreach (int slot in slots)
        {
            Item frame = ItemRegistry.Create("(F)" + ItemId(slot));
            if (!me.addItemToInventoryBool(frame))
                Game1.createItemDebris(frame, me.getStandingPosition(), me.FacingDirection, me.currentLocation);
        }
        Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.photo.hud.taken")) { noIcon = true });
    }

    // ------------------------------------------------------------------ the album

    /// <summary>Looking closely at a photo on the wall opens the album on that photo.</summary>
    private static void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!ValleyBuddies.Utilities.Moment.IsFree || !PhoneScreen.IsAction(e.Button) || _helper == null || Current.Value != null)
            return;
        GameLocation place = Game1.player.currentLocation;
        if (place == null)
            return;
        Vector2 tile = PhoneScreen.TileOf(e);
        // with a finger any place can be touched, and what is on the other side of the room is only a place to walk to
        if (PhoneScreen.IsTap(e.Button) && Vector2.Distance(tile, Game1.player.Tile) > 4f)
            return;
        if (TryShowPhotoTo(Game1.player, place, tile))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }

        if (place.furniture.Count == 0)
            return;
        var point = new Point((int)tile.X * 64 + 32, (int)tile.Y * 64 + 32);
        foreach (Furniture furniture in place.furniture)
        {
            if (furniture.ItemId == null || !furniture.ItemId.StartsWith(ItemPrefix, StringComparison.Ordinal) || !furniture.GetBoundingBox().Contains(point))
                continue;
            int.TryParse(furniture.ItemId[ItemPrefix.Length..], out int slot);
            _helper.Input.Suppress(e.Button);
            OpenAlbum(slot);
            return;
        }
    }

    /// <summary>
    /// A framed photo in the hand, offered to somebody. Whoever is in it keeps it, moved, to hang it at home (once a day
    /// each). A partner who is not in it, looking at the player next to somebody else they could have dated, is hurt and
    /// gives it back. Anybody else admires it and gives it back. Only the player's own bag and friendship are touched.
    /// </summary>
    private static bool TryShowPhotoTo(Farmer me, GameLocation place, Vector2 tile)
    {
        if (me.ActiveItem is not Furniture frame || frame.ItemId == null || !frame.ItemId.StartsWith(ItemPrefix, StringComparison.Ordinal))
            return false;
        NPC? who = place.isCharacterAtTile(tile) ?? place.isCharacterAtTile(tile + new Vector2(0f, 1f));
        if (who == null || !who.IsVillager || Vector2.Distance(who.Tile, me.Tile) > 2.2f)
            return false;
        int.TryParse(frame.ItemId[ItemPrefix.Length..], out int slot);
        Photo? photo = All().FirstOrDefault(p => p.Slot == slot);
        if (photo == null)
            return false;

        who.faceGeneralDirection(me.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
        bool inIt = photo.People.Any(name => string.Equals(name, who.Name, StringComparison.OrdinalIgnoreCase));
        if (inIt)
        {
            string key = GiftPrefix + who.Name;
            string today = Game1.Date.TotalDays.ToString();
            if (me.modData.TryGetValue(key, out string? last) && last == today)
            {
                Api.ShowCompanionBubble(who, I18n.Get("keepsake.photo.gift.again"), 4200);
                return true;
            }

            me.modData[key] = today;
            me.removeItemFromInventory(frame);
            me.changeFriendship(60, who);
            SlowJealousy.Soothe(me, who.Name, 12);
            who.doEmote(20);
            Game1.playSound("give_gift");
            Api.ShowCompanionBubble(who, I18n.Get($"keepsake.photo.gift.happy.{1 + Game1.random.Next(2)}"), 5200);
            _monitor?.Log($"[Photo] {me.Name} gave photo {slot} to {who.Name}, who is in it", LogLevel.Trace);
            return true;
        }

        bool partner = me.friendshipData.TryGetValue(who.Name, out Friendship? bond) && (bond.IsDating() || bond.IsEngaged() || bond.IsMarried()) && !bond.IsRoommate();
        NPC? rival = partner
            ? photo.People.Select(name => Game1.getCharacterFromName(name, mustBeVillager: false)).FirstOrDefault(other => other != null && other.datable.Value)
            : null;
        if (rival != null)
        {
            string key = HurtPrefix + who.Name;
            string today = Game1.Date.TotalDays.ToString();
            if (!me.modData.TryGetValue(key, out string? last) || last != today)
            {
                me.modData[key] = today;
                me.changeFriendship(-40, who);
            }

            SlowJealousy.Sting(me, who.Name, rival.Name, "photo", 15);
            who.doEmote(12);
            Game1.playSound("cancel");
            Api.ShowCompanionBubble(who, I18n.Get($"keepsake.photo.gift.jealous.{1 + Game1.random.Next(2)}", new { other = rival.displayName }), 5200);
            _monitor?.Log($"[Photo] {me.Name} showed photo {slot} with {rival.Name} to partner {who.Name}", LogLevel.Trace);
            return true;
        }

        who.doEmote(32);
        Api.ShowCompanionBubble(who, I18n.Get("keepsake.photo.gift.other"), 4200);
        return true;
    }

    /// <summary>Opens the album, on a photo if it is still there. False when there is no photo at all.</summary>
    public static bool OpenAlbum(int slot = 0)
    {
        if (All().Count == 0)
            return false;
        Refresh();
        Game1.playSound("bigSelect");
        Game1.activeClickableMenu = new PhotoAlbumMenu(slot);
        return true;
    }

    /// <summary>Another frame of a photo, for another wall.</summary>
    public static bool FrameCopy(Farmer me, int slot)
    {
        if (me.Money < CopyPrice)
            return false;
        Item frame = ItemRegistry.Create("(F)" + ItemId(slot));
        if (!me.addItemToInventoryBool(frame))
            return false;
        me.Money -= CopyPrice;
        return true;
    }
}
