using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Air;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Card;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Systems.HatFriend;
using ValleyBuddies.Systems.Swim;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Memories;
using ValleyBuddies.Systems.Mishaps;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Tidy;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

/// <summary>
/// The front door of version 11: it listens to the game for the clouds and everything that came with them, so the entry of
/// the mod only has to open it once.
/// </summary>
internal static class TogetherModule
{
    private static IModHelper _helper = null!;

    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        Parts.Do("TogetherOptions", () => TogetherOptions.Load(helper, monitor));
        Parts.Do("TogetherPost", () => TogetherPost.Initialize(helper, monitor));
        Parts.Do("LittleThings", () => LittleThings.Register(helper));
        Parts.Do("CloudThought", static () => CloudThought.Initialize());
        Parts.Do("SkyShot", () => SkyShot.Initialize(monitor));
        Parts.Do("SkyMoments", static () => SkyMoments.Initialize());
        Parts.Do("StarBirth", static () => StarBirth.Initialize());
        Parts.Do("SkyFrame", () => SkyFrame.Register(helper));
        Parts.Do("SkyCommands", () => SkyCommands.Register(helper, monitor));
        Parts.Do("DuoModule", () => DuoModule.Initialize(monitor));
        Parts.Do("DuoCommands", () => DuoCommands.Register(helper, monitor));
        Parts.Do("GameHost", static () => GameHost.Initialize());
        Parts.Do("GameKeepsakes", () => GameKeepsakes.Register(helper));
        Parts.Do("GameCommands", () => GameCommands.Register(helper, monitor));
        Parts.Do("WardrobeModule", () => WardrobeModule.Initialize(helper, monitor));
        Parts.Do("OrderPost", () => OrderPost.Initialize(helper));
        Parts.Do("OrderCommands", () => OrderCommands.Register(helper, monitor));
        Parts.Do("AirModule", () => AirModule.Initialize(helper, monitor));
        Parts.Do("MakeWay", () => MakeWay.Initialize(helper, monitor));
        Parts.Do("AliveVoice", () => AliveVoice.Initialize(helper, monitor));
        Parts.Do("TidyModule", () => TidyModule.Initialize(helper));
        Parts.Do("EveningModule", () => EveningModule.Initialize(helper));
        Parts.Do("BedtimeModule", () => BedtimeModule.Initialize(helper));
        Parts.Do("ChildhoodModule", () => ChildhoodModule.Initialize(helper));
        Parts.Do("SchoolDays", static () => SchoolDays.Initialize());
        Parts.Do("FamilyLife", () => FamilyLife.Initialize(helper));
        Parts.Do("KidCurtain", static () => KidCurtain.Initialize());
        Parts.Do("ShopHouse", () => ShopHouse.Initialize(helper));
        Parts.Do("ShopInside", static () => ShopInside.Initialize());
        Parts.Do("ShopBook", static () => ShopBook.Initialize());
        Parts.Do("HatFriend", () => HatFriendModule.Initialize(helper, monitor));
        Parts.Do("Mishaps", () => MishapModule.Initialize(helper, monitor));

        helper.Events.GameLoop.GameLaunched += (_, _) => SkyTune.Register(helper, monitor);
        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            Parts.Do("SkyMoments", static () => SkyMoments.NewDay());
            Parts.Do("MemoryTalk", static () => MemoryTalk.NewDay());
            Parts.Do("DuoModule", static () => DuoModule.NewDay());
            Parts.Do("GameHost", static () => GameHost.NewDay());
            Parts.Do("OrderBook", static () => OrderBook.NewDay());
            Parts.Do("EveningModule", static () => EveningModule.NewDay());
            Parts.Do("BedtimeModule", static () => BedtimeModule.NewDay());
            Parts.Do("ChildhoodModule", static () => ChildhoodModule.NewDay());
            Parts.Do("FamilyLife", static () => FamilyLife.NewDay());
            Parts.Do("Shoulders", static () => Shoulders.NewDay());
            Parts.Do("KidTalk", static () => KidTalk.NewDay());
            Parts.Do("SchoolDays", static () => SchoolDays.NewDay());
            Parts.Do("ShopFolk", static () => ShopFolk.NewDay());
            Parts.Do("ShopBook", static () => ShopBook.NewDay());
            Parts.Do("HatFriend", static () => HatFriendModule.NewDay());
            Parts.Do("Mishaps", static () => MishapModule.NewDay());
            if (ModEntry.Config.EnableMod)
                Parts.Do("AirModule", static () => AirModule.NewDay());
        };
        helper.Events.GameLoop.DayEnding += (_, _) =>
        {
            Parts.Do("SeaBath", static () => SeaBath.Stop());
            Parts.Do("HideAndSeek", static () => HideAndSeek.Stop());
            Parts.Do("Shoulders", static () => Shoulders.Stop(isTold: false));
            Parts.Do("SchoolDays", static () => SchoolDays.EndDay());
            Parts.Do("ShopBook", static () => ShopBook.EndDay());
            Parts.Do("KidCurtain", static () => KidCurtain.BringBack());
            Parts.Do("HatFriend", static () => HatFriendModule.EndDay());
            Parts.Do("Mishaps", static () => MishapModule.Stop());
            // the farm keeps the closets, so only who runs it opens them
            if (Context.IsMainPlayer && ModEntry.Config.EnableMod)
                Parts.Do("Closets", static () => Closets.ChooseForTomorrow());
        };
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Reset();
        helper.Events.Display.RenderedStep += OnRenderedStep;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.Display.RenderedHud += OnRenderedHud;
        helper.Events.Display.RenderedActiveMenu += OnRenderedActiveMenu;
        helper.Events.Display.MenuChanged += (_, e) =>
        {
            TalkAmount.MenuChanged(e.OldMenu);
            if (!Awake)
                return;
            TidyTalk.MenuChanged(e.NewMenu);
            Parts.Do("EveningModule", static menu => EveningModule.MenuChanged(menu), e.NewMenu);
        };
        helper.Events.Player.Warped += (_, e) =>
        {
            if (!e.IsLocalPlayer || !Awake)
                return;
            TidyTalk.Left(e.OldLocation);
            Parts.Do("SeaBath", static () => SeaBath.Stop());
        };
        PhoneScreen.Listen(helper);
        helper.Events.Input.ButtonPressed += OnButtonPressed;
    }

    /// <summary>The options have just been saved: whatever is off now lets go of what it had in its hands.</summary>
    internal static void OptionsChanged()
    {
        TogetherOptions now = TogetherOptions.Current;
        if (!now.NaturalWalking)
            WalkTogether.Forget();
        if (!now.HoldHands)
            HandInHand.Forget();
        if (!now.Footprints)
            Footprints.Forget();
        if (!now.TidyChests || !now.TidyOffers)
            TidyTalk.Forget();
    }

    private static bool Awake => Context.IsWorldReady && ModEntry.Config.EnableMod;

    /// <summary>Whether a neighbor is in the middle of something of the two, so nothing else has to move them.</summary>
    internal static bool Holds(string who) => DuoModule.Holds(who) || Puppet.Holds(who);

    /// <summary>Alone, a menu stops the world; with more players it goes on.</summary>
    private static bool IsTimeRunning => !Game1.paused && (Context.IsMultiplayer || Game1.activeClickableMenu == null);

    private static void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        Parts.Do("CloudWheel", static () => CloudWheel.Watch());
        Parts.Do("ShopRoom", static () => ShopRoom.Watch());
        if (e.IsMultipleOf(180))
            Parts.Do("CloudSpeech", static () => CloudSpeech.Tidy());
        if (e.IsMultipleOf(30))
            Parts.Do("CloudThought", static () => CloudThought.Tidy());
        if (!Awake)
            return;
        Parts.Do("NpcChatEcho", static () => Utilities.NpcChatEcho.Watch());
        Parts.Do("SkyShot", static () => SkyShot.Tick());
        Parts.Do("StarBirth", static () => StarBirth.Tick());
        Parts.Do("DuoModule", static now => DuoModule.Tick(now), e.Ticks);
        Parts.Do("GameHost", static () => GameHost.Tick());
        Parts.Do("AirModule", static now => AirModule.Tick(now), e.Ticks);
        Parts.Do("GameKeepsakes", static () => GameKeepsakes.Tick());
        Parts.Do("WardrobeModule", static now => WardrobeModule.Tick(now), e.Ticks);
        Parts.Do("OrderPost", static now => OrderPost.Tick(now), e.Ticks);
        Parts.Do("TidyModule", static now => TidyModule.Tick(now), e.Ticks);
        Parts.Do("EveningModule", static now => EveningModule.Tick(now), e.Ticks);
        Parts.Do("BedtimeModule", static now => BedtimeModule.Tick(now), e.Ticks);
        Parts.Do("ChildhoodModule", static now => ChildhoodModule.Tick(now), e.Ticks);
        Parts.Do("FamilyLife", static now => FamilyLife.Tick(now), e.Ticks);
        Parts.Do("Grandchildren", static now => Grandchildren.Tick(now), e.Ticks);
        Parts.Do("SchoolDays", static now => SchoolDays.Tick(now), e.Ticks);
        Parts.Do("Shoulders", static now => Shoulders.Tick(now), e.Ticks);
        Parts.Do("ShopBook", static now => ShopBook.Tick(now), e.Ticks);
        Parts.Do("ShopFolk", static now => ShopFolk.Tick(now), e.Ticks);
        Parts.Do("HideAndSeek", static () => HideAndSeek.Tick());
        Parts.Do("HatFriend", static now => HatFriendModule.Tick(now), e.Ticks);
        Parts.Do("Mishaps", static () => MishapModule.Tick());
        Parts.Do("SeaBath", static () => SeaBath.Tick());
        if (!Game1.paused)
            Parts.Do("Footprints", static () => Footprints.Tick());
        if (e.IsMultipleOf(SkyMoments.Every) && IsTimeRunning && !GameHost.IsOn)
            Parts.Do("SkyMoments", static () => SkyMoments.Tick());
        if (TogetherOptions.Current.Memories && e.IsMultipleOf(SceneWatch.Every))
        {
            Parts.Do("SceneWatch", static () => SceneWatch.Tick());
            if (!Game1.eventUp && !SceneIndex.IsReady)
                Parts.Do("SceneIndex", static () => SceneIndex.Step());
        }
        if (!GameHost.IsOn && !FlightHost.IsOn && !PhotoStudio.Busy)
        {
            if (e.IsMultipleOf(MemoryTalk.Every))
                Parts.Do("MemoryTalk", static () => MemoryTalk.Tick());
            if (e.IsMultipleOf(TidyTalk.Every))
                Parts.Do("TidyTalk", static () => TidyTalk.Tick());
        }
        if (ValleyBuddies.Utilities.Moment.IsFree && !PhotoStudio.Busy && !GameHost.IsOn)
            Parts.Do("Hover", static () => Hover());
    }

    /// <summary>The cursor tells that something of this mod can be touched.</summary>
    private static void Hover()
    {
        int x = Game1.getMouseX(ui_scale: true), y = Game1.getMouseY(ui_scale: true);
        if (StarBirth.SignAt(x, y) != null || LivingCard.IsOver(x, y))
        {
            DevicePieces.ShowCursor(DevicePieces.GrabCursor);
            return;
        }
        var world = new Vector2(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);
        if (MishapModule.IsUnder(world))
        {
            DevicePieces.ShowCursor(DevicePieces.GrabCursor);
            return;
        }
        if (CloudThought.At(world) is { } thinker && SkyMoments.WishOf(thinker.Name) != null)
            DevicePieces.ShowCursor(DevicePieces.TalkCursor);
        else if (ShopFolk.IsUnder(world) || HatFriendModule.IsUnder(world))
            DevicePieces.ShowCursor(DevicePieces.TalkCursor);
        else if (ShopInside.IsUnder(world) || Parking.IsUnder(world) || EveningModule.IsUnder(world) || BedtimeModule.IsUnder(world) || ChildhoodModule.IsUnder(world) || FamilyLife.IsUnder(world)
            || (HideAndSeek.IsOn ? HideAndSeek.IsUnder(world) : Shoulders.IsUnder(world) || SchoolDays.IsUnder(world) || Grandchildren.IsUnder(world) || KidTalk.IsUnder(world) || FamilyKeepsakes.IsUnder(world)))
            DevicePieces.ShowCursor(DevicePieces.GrabCursor);
        else if (SkyFrame.SkyAt(Game1.currentLocation, world, Game1.player) != null || GameKeepsakes.IsUnder(Game1.currentLocation, world, Game1.player))
            DevicePieces.ShowCursor(DevicePieces.LookCursor);
    }

    /// <summary>What belongs among the people of the map: it is sorted with them, so a tree can stand in front.</summary>
    private static void OnRenderedStep(object? sender, RenderedStepEventArgs e)
    {
        if (e.Step == StardewValley.Mods.RenderSteps.GlobalFade && Awake)
            Parts.Do("FlightHost", static b => FlightHost.DrawOverFade(b), e.SpriteBatch);
        if (e.Step != StardewValley.Mods.RenderSteps.World_Sorted || !Awake || Game1.currentLocation == null)
            return;
        Parts.Do("Footprints", static b => Footprints.Draw(b), e.SpriteBatch);
        Parts.Do("SeaBath", static b => SeaBath.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("StarBirth", static b => StarBirth.DrawGround(b), e.SpriteBatch);
        Parts.Do("HandInHand", static b => HandInHand.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("WardrobeModule", static b => WardrobeModule.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("GameKeepsakes", static b => GameKeepsakes.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("TidyShow", static b => TidyShow.DrawWorld(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("EveningModule", static b => EveningModule.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("Grandchildren", static b => Grandchildren.Draw(b), e.SpriteBatch);
        Parts.Do("SchoolDays", static b => SchoolDays.Draw(b), e.SpriteBatch);
        Parts.Do("ShopHouse", static b => ShopHouse.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("ShopInside", static b => ShopInside.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("ShopFolk", static b => ShopFolk.Draw(b), e.SpriteBatch);
        Parts.Do("HideAndSeek", static b => HideAndSeek.Draw(b), e.SpriteBatch);
        Parts.Do("Shoulders", static b => Shoulders.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("HatFriend", static b => HatFriendModule.Draw(b), e.SpriteBatch);
        Parts.Do("Mishaps", static b => MishapModule.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("AirModule", static b => AirModule.Draw(b, Game1.currentLocation), e.SpriteBatch);
        Parts.Do("GameHost", static b => GameHost.DrawWorld(b), e.SpriteBatch);
    }

    /// <summary>What floats over the world and the night does not darken.</summary>
    private static void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (Awake)
        {
            Parts.Do("SkyShot", static b => SkyShot.TakeIfAsked(b), e.SpriteBatch);     // first: the photo has only the world in it
            if (Game1.currentLocation != null)
            {
                Parts.Do("SkyFrame", static b => SkyFrame.Shine(b, Game1.currentLocation, Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0), e.SpriteBatch);
                Parts.Do("GameKeepsakes", static b => GameKeepsakes.DrawAbove(b, Game1.currentLocation), e.SpriteBatch);
            }
            Parts.Do("AirModule", static b => AirModule.DrawAbove(b), e.SpriteBatch);
            Parts.Do("CloudThought", static b => CloudThought.Draw(b), e.SpriteBatch);
            Parts.Do("DuoModule", static b => DuoModule.Draw(b), e.SpriteBatch);
            Parts.Do("GameHost", static b => GameHost.DrawAbove(b), e.SpriteBatch);
            Parts.Do("FlightHost", static b => FlightHost.DrawAbove(b), e.SpriteBatch);
            if (Game1.currentLocation != null && !GameHost.IsOn)
                Parts.Do("OrderPost", static b => OrderPost.DrawAlert(b), e.SpriteBatch);
            Parts.Do("SkyShot", static b => SkyShot.TakeIfAsked(b, playing: true), e.SpriteBatch);
        }
        if (Awake && Game1.currentLocation != null)
        {
            Parts.Do("Grandchildren", static b => Grandchildren.DrawAbove(b), e.SpriteBatch);
            Parts.Do("SchoolDays", static b => SchoolDays.DrawAbove(b), e.SpriteBatch);
            Parts.Do("Shoulders", static b => Shoulders.DrawAbove(b), e.SpriteBatch);
            Parts.Do("ShopFolk", static b => ShopFolk.DrawAbove(b), e.SpriteBatch);
            Parts.Do("HatFriend", static b => HatFriendModule.DrawAbove(b), e.SpriteBatch);
            Parts.Do("Mishaps", static b => MishapModule.DrawAbove(b), e.SpriteBatch);
        }
        Parts.Do("CloudSpeech", static b => CloudSpeech.Flush(b), e.SpriteBatch);
        if (Awake && Game1.currentLocation != null)
            Parts.Do("HideAndSeek", static b => HideAndSeek.DrawAbove(b), e.SpriteBatch);
        if (!Awake || GameHost.HidesMap)
            return;
        Parts.Do("MemoryTalk", static b => MemoryTalk.Draw(b), e.SpriteBatch);
        Parts.Do("TidyTalk", static b => TidyTalk.Draw(b), e.SpriteBatch);
        Parts.Do("Offering", static b => Offering.Draw(b), e.SpriteBatch);
        Parts.Do("StarBirth", static b => StarBirth.DrawWorld(b), e.SpriteBatch);
        Parts.Do("DuoShow", static b => DuoShow.Draw(b), e.SpriteBatch);
        Parts.Do("DuoModule", static b => DuoModule.TakeFace(b), e.SpriteBatch);
    }

    /// <summary>After the card and the other signs of the mod: the curtain of a game goes over all of them.</summary>
    [EventPriority(EventPriority.Low)]
    private static void OnRenderedHud(object? sender, RenderedHudEventArgs e)
    {
        Parts.Do("CloudWheel", static b => CloudWheel.DrawLeaving(b), e.SpriteBatch);
        if (Awake && !GameHost.IsOn)
            Parts.Do("StarBirth", static b => StarBirth.DrawSign(b), e.SpriteBatch);
        Parts.Do("SkyMenu", static b => SkyMenu.DrawLeaving(b), e.SpriteBatch);
        if (!Awake)
            return;
        if (!GameHost.IsOn && !FlightHost.IsOn)
        {
            Parts.Do("TidyShow", static b => TidyShow.DrawNames(b), e.SpriteBatch);
            Parts.Do("ShopInside", static b => ShopInside.DrawSigns(b), e.SpriteBatch);
        }
        Parts.Do("GameHost", static b => GameHost.DrawSigns(b), e.SpriteBatch);
        Parts.Do("AirModule", static b => AirModule.DrawSigns(b), e.SpriteBatch);
        Parts.Do("HatFriend", static b => HatFriendModule.DrawHud(b, isOverMenu: false), e.SpriteBatch);
    }

    private static void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
    {
        if (Awake)
            Parts.Do("HatFriend", static b => HatFriendModule.DrawHud(b, isOverMenu: true), e.SpriteBatch);
    }

    private static void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        // whoever writes in the chat does not whistle, nor take out anything
        if (!Awake || !ValleyBuddies.Utilities.Moment.IsFree || PhotoStudio.Busy || Game1.chatBox?.isActive() == true)
            return;
        if (FlightHost.IsOn)
        {
            if (FlightHost.Press(e.Button))
                _helper.Input.Suppress(e.Button);
            return;
        }
        if (GameHost.IsOn)
        {
            // everything is for the game now; a button it wants to feel held is not taken away
            if (GameHost.Press(e.Button, e.Cursor.AbsolutePixels, out bool isHeld) && !isHeld)
                _helper.Input.Suppress(e.Button);
            return;
        }
        if (TogetherOptions.Current.DuoKey.JustPressed() && DuoModule.Press())
        {
            TalkAmount.Answering();
            _helper.Input.SuppressActiveKeybinds(TogetherOptions.Current.DuoKey);
            return;
        }
        if (TogetherOptions.Current.KartKey.JustPressed() && (Air.Races.RaceHost.Join() || Parking.Whistle()))
        {
            _helper.Input.SuppressActiveKeybinds(TogetherOptions.Current.KartKey);
            return;
        }
        if (TogetherOptions.Current.GiftKey.JustPressed() && Offering.Give())
        {
            _helper.Input.SuppressActiveKeybinds(TogetherOptions.Current.GiftKey);
            return;
        }
        // on a phone there is no button to talk: a finger does everything, and it means just the place it touches
        bool isTap = PhoneScreen.IsTap(e.Button), action = isTap || e.Button.IsActionButton();
        if ((action || e.Button.IsUseToolButton()) && StarBirth.SignAt(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)) is { } friend)
        {
            _helper.Input.Suppress(e.Button);
            SkyMenu.Open(friend.Name);
            return;
        }
        if (isTap && (_helper.Input.IsSuppressed(e.Button) || IsOverSigns()))
            return;
        Vector2 world = e.Cursor.AbsolutePixels, tile = PhoneScreen.TileOf(e);
        bool isPointed = DevicePieces.WasMouseVisible;
        // in the water, a splash
        if (SeaBath.Press(e.Button, e.Cursor.AbsolutePixels))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // something is going wrong right in front of you: either hand will do
        if ((action || e.Button.IsUseToolButton()) && MishapModule.Press(world, tile, isPointed))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        if (!action)
            return;
        // somebody offers to put your chests in order, or is at it
        if (TidyTalk.Answer(e.Cursor, IsFree(world)))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // somebody has just remembered something of the two of you
        if (MemoryTalk.Answer(e.Cursor, IsFree(world)))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // somebody goes by in a plane, and you wave at them
        if (Air.Ground.Overhead.Hail(world))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // somebody asked for just what is in your hand
        if (OrderPost.TryHandOver(world, tile))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }

        if (Parking.Touch(world, tile))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }

        // dinner is on the table, somebody has an idea for tonight, or a little one wants a story
        if (HideAndSeek.Press(world, tile, isPointed)
            || EveningModule.Press(world, tile, isPointed)
            || ChildhoodModule.Press(world, tile, isPointed)
            || BedtimeModule.Press(world, tile, isPointed)
            || FamilyLife.Press(world, tile, isPointed)
            || Shoulders.Press(world, isPointed)
            || SchoolDays.Press(world, tile, isPointed)
            || ShopFolk.Press(world, tile, isPointed)
            || isPointed && ShopInside.Press(world)
            || Grandchildren.Press(world, tile, isPointed)
            || KidTalk.Press(world, tile, isPointed)
            || FamilyKeepsakes.Press(world, tile, isPointed)
            || HatFriendModule.Press(world, tile, isPointed))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }

        // with a gamepad the pointer is hidden and may have been left anywhere. And a finger that only wants to walk does not
        // burst the words that somebody is saying
        if (isPointed
            && (CloudThought.At(world) is { } thinker && SkyMoments.AskAbout(thinker)
                || !isTap && CloudSpeech.Enabled && IsFree(world) && TryPopCloud(e)))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        Vector2 middle = tile * 64f + new Vector2(32f);
        string? sky = SkyFrame.SkyAt(Game1.currentLocation, world, Game1.player) ?? SkyFrame.SkyAt(Game1.currentLocation, middle, Game1.player);
        if (sky != null)
        {
            _helper.Input.Suppress(e.Button);
            SkyMenu.Open(sky);
        }
        else if (isPointed && GameKeepsakes.Touch(Game1.currentLocation, world, Game1.player, isTile: false)
                 || GameKeepsakes.Touch(Game1.currentLocation, middle, Game1.player, isTile: true))
        {
            _helper.Input.Suppress(e.Button);
        }
    }

    /// <summary>Whether the finger is on the tools or on the card of the companions, and not on the map that is behind them.</summary>
    private static bool IsOverSigns()
    {
        int x = Game1.getMouseX(ui_scale: true), y = Game1.getMouseY(ui_scale: true);
        return DevicePieces.PhoneTools().Contains(x, y) || LivingCard.Has(x, y);
    }

    /// <summary>
    /// v13.1.1 On a phone the player touches somebody, the farmer walks up to them, and only then the game talks to them. No button is
    /// pressed at that moment, so whatever they wanted to say is asked here, before anything else opens. True when they had something.
    /// On a computer the button has already asked, and this always says no.
    /// </summary>
    internal static bool Greets(NPC who)
    {
        if (!PhoneScreen.IsPhone || !Awake || !ValleyBuddies.Utilities.Moment.IsFree || PhotoStudio.Busy || FlightHost.IsOn || GameHost.IsOn || !ReferenceEquals(who.currentLocation, Game1.currentLocation))
            return false;
        Vector2 body = who.Position + new Vector2(32f, 0f), tile = who.Tile;
        return TidyTalk.Meets(who)
            || MemoryTalk.Meets(who)
            || OrderPost.TryHandOver(body, tile)
            || EveningModule.Press(body, tile, isMouse: true)
            || ChildhoodModule.Press(body, tile, isMouse: true)
            || BedtimeModule.Press(body, tile, isMouse: true)
            || FamilyLife.Press(body, tile, isMouse: true)
            || SchoolDays.Press(body, tile, isMouse: true)
            || KidTalk.Press(body, tile, isMouse: true);
    }

    /// <summary>Whether a click there means nothing else. A cloud never comes between the farmer and a neighbour, an animal, a chest, a door or a ripe crop.</summary>
    /// <param name="isTreeFine">The game shakes a tree when it is pressed on. Whoever hides behind one goes before that.</param>
    internal static bool IsFree(Vector2 world, bool isTreeFine = false)
    {
        GameLocation? place = Game1.currentLocation;
        if (place == null)
            return false;
        // like the game, which also answers for the tile below the pointer
        var tile = new Vector2(MathF.Floor(world.X / 64f), MathF.Floor(world.Y / 64f));
        if (IsGameThing(tile) || IsGameThing(tile + Vector2.UnitY))
            return false;
        foreach (NPC somebody in place.characters)
        {
            if (!somebody.IsInvisible && IsOn(somebody.Position, world))
                return false;
        }
        foreach (Farmer farmer in place.farmers)
        {
            if (!farmer.IsLocalPlayer && IsOn(farmer.Position, world))
                return false;
        }
        foreach (FarmAnimal animal in place.animals.Values)
        {
            if (animal.GetCursorPetBoundingBox().Contains(world))
                return false;
        }
        return !place.objects.ContainsKey(tile)
            && !(place.terrainFeatures.TryGetValue(tile, out var ground) && ground is StardewValley.TerrainFeatures.HoeDirt soil && soil.readyForHarvest());

        bool IsGameThing(Vector2 at) => DevicePieces.IsGameThingAt(place, at)
            && !(isTreeFine && place.terrainFeatures.TryGetValue(at, out var grown) && grown is StardewValley.TerrainFeatures.Tree);
    }

    /// <summary>The body of somebody as it is seen, from the hair to the shoes.</summary>
    internal static bool IsOn(Vector2 position, Vector2 world) =>
        world.X >= position.X && world.X < position.X + 64f && world.Y >= position.Y - 64f && world.Y < position.Y + 64f;

    /// <summary>A cloud under the cursor bursts, and a friend who is talking to you finds it funny.</summary>
    private static bool TryPopCloud(ButtonPressedEventArgs e)
    {
        NPC? speaker = CloudSpeech.At(e.Cursor.AbsolutePixels);
        if (speaker == null)
            return false;

        CloudSpeech.Pop(speaker);
        _helper.Reflection.GetField<int>(speaker, "textAboveHeadTimer").SetValue(CloudSpeech.FarewellMs - 1);
        Game1.playSound("dwop");
        if (!speaker.IsEmoting && Game1.random.Next(3) == 0 && Vector2.Distance(speaker.Tile, Game1.player.Tile) < 8f)
            speaker.doEmote(32);
        return true;
    }

    private static void Reset()
    {
        Parts.Do("CloudWheel", static () => CloudWheel.Reset());
        Parts.Do("LivingCard", static () => LivingCard.Forget());
        Parts.Do("CloudSpeech", static () => CloudSpeech.Reset());
        Parts.Do("CloudThought", static () => CloudThought.Reset());
        Parts.Do("TalkAmount", static () => TalkAmount.Forget());
        Parts.Do("WalkTogether", static () => WalkTogether.Forget());
        Parts.Do("SmoothSteps", static () => SmoothSteps.Forget());
        Parts.Do("HandInHand", static () => HandInHand.Forget());
        Parts.Do("Offering", static () => Offering.Forget());
        Parts.Do("Footprints", static () => Footprints.Forget());
        Parts.Do("DuoModule", static () => DuoModule.Forget());
        Parts.Do("GameHost", static () => GameHost.Forget());
        Parts.Do("EveningModule", static () => EveningModule.Forget());
        Parts.Do("BedtimeModule", static () => BedtimeModule.Forget());
        Parts.Do("ChildhoodModule", static () => ChildhoodModule.Forget());
        Parts.Do("FamilyLife", static () => FamilyLife.Forget());
        Parts.Do("Grandchildren", static () => Grandchildren.Forget());
        Parts.Do("Shoulders", static () => Shoulders.Forget());
        Parts.Do("HideAndSeek", static () => HideAndSeek.Forget());
        Parts.Do("SchoolDays", static () => SchoolDays.Forget());
        Parts.Do("ShopFolk", static () => ShopFolk.Forget());
        Parts.Do("HatFriend", static () => HatFriendModule.Forget());
        Parts.Do("Mishaps", static () => MishapModule.Forget());
        Parts.Do("ShopBook", static () => ShopBook.Forget());
        Parts.Do("ShopHouse", static () => ShopHouse.Forget());
        Parts.Do("SeaBath", static () => SeaBath.Forget());
        Parts.Do("ShopShelf", static () => ShopShelf.Forget());
        Parts.Do("Little", static () => Childhood.Little.Forget());
        Parts.Do("AirModule", static () => AirModule.Forget());
        Parts.Do("ShopRoom", static () => ShopRoom.Forget());
        Parts.Do("OrderBook", static () => OrderBook.Forget());
        Parts.Do("OrderPost", static () => OrderPost.Forget());
        Parts.Do("SkyMoments", static () => SkyMoments.Forget());
        Parts.Do("MemoryTalk", static () => MemoryTalk.Forget());
        Parts.Do("TidyModule", static () => TidyModule.Forget());
        Parts.Do("StarBirth", static () => StarBirth.Forget());
        Parts.Do("SkyTune", static () => SkyTune.StopMusic());
        Parts.Do("SkyInk", static () => SkyInk.Forget());
        Parts.Do("CloudMedallion", static () => CloudMedallion.Forget());
        Parts.Do("CloudVeil", static () => CloudVeil.Forget());
        Parts.Do("CloudText", static () => CloudText.Forget());
        Parts.Do("SkyDisc", static () => SkyDisc.Forget());
    }
}
