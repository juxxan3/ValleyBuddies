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
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Memories;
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
        TogetherOptions.Load(helper, monitor);
        TogetherPost.Initialize(helper, monitor);
        LittleThings.Register(helper);
        CloudThought.Initialize();
        SkyShot.Initialize(monitor);
        SkyMoments.Initialize();
        StarBirth.Initialize();
        SkyFrame.Register(helper);
        SkyCommands.Register(helper, monitor);
        DuoModule.Initialize(monitor);
        DuoCommands.Register(helper, monitor);
        GameHost.Initialize();
        GameKeepsakes.Register(helper);
        GameCommands.Register(helper, monitor);
        WardrobeModule.Initialize(helper, monitor);
        OrderPost.Initialize(helper);
        OrderCommands.Register(helper, monitor);
        AirModule.Initialize(helper, monitor);
        MakeWay.Initialize(helper, monitor);
        AliveVoice.Initialize(helper, monitor);
        TidyModule.Initialize(helper);

        helper.Events.GameLoop.GameLaunched += (_, _) => SkyTune.Register(helper, monitor);
        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            SkyMoments.NewDay();
            MemoryTalk.NewDay();
            DuoModule.NewDay();
            GameHost.NewDay();
            OrderBook.NewDay();
            if (ModEntry.Config.EnableMod)
                AirModule.NewDay();
        };
        helper.Events.GameLoop.DayEnding += (_, _) =>
        {
            // the farm keeps the closets, so only who runs it opens them
            if (Context.IsMainPlayer && ModEntry.Config.EnableMod)
                Closets.ChooseForTomorrow();
        };
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Reset();
        helper.Events.Display.RenderedStep += OnRenderedStep;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.Display.RenderedHud += OnRenderedHud;
        helper.Events.Display.MenuChanged += (_, e) =>
        {
            TalkAmount.MenuChanged(e.OldMenu);
            if (Awake)
                TidyTalk.MenuChanged(e.NewMenu);
        };
        helper.Events.Player.Warped += (_, e) =>
        {
            if (e.IsLocalPlayer && Awake)
                TidyTalk.Left(e.OldLocation);
        };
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
        CloudWheel.Watch();
        ShopRoom.Watch();
        if (e.IsMultipleOf(180))
            CloudSpeech.Tidy();
        if (e.IsMultipleOf(30))
            CloudThought.Tidy();
        if (!Awake)
            return;
        Utilities.NpcChatEcho.Watch();
        SkyShot.Tick();
        StarBirth.Tick();
        DuoModule.Tick(e.Ticks);
        GameHost.Tick();
        AirModule.Tick(e.Ticks);
        GameKeepsakes.Tick();
        WardrobeModule.Tick(e.Ticks);
        OrderPost.Tick(e.Ticks);
        TidyModule.Tick(e.Ticks);
        if (!Game1.paused)
            Footprints.Tick();
        if (e.IsMultipleOf(SkyMoments.Every) && IsTimeRunning && !GameHost.IsOn)
            SkyMoments.Tick();
        if (TogetherOptions.Current.Memories && e.IsMultipleOf(SceneWatch.Every))
        {
            SceneWatch.Tick();
            if (!Game1.eventUp && !SceneIndex.IsReady)
                SceneIndex.Step();
        }
        if (!GameHost.IsOn && !FlightHost.IsOn && !PhotoStudio.Busy)
        {
            if (e.IsMultipleOf(MemoryTalk.Every))
                MemoryTalk.Tick();
            if (e.IsMultipleOf(TidyTalk.Every))
                TidyTalk.Tick();
        }
        if (ValleyBuddies.Utilities.Moment.IsFree && !PhotoStudio.Busy && !GameHost.IsOn)
            Hover();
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
        if (CloudThought.At(world) is { } thinker && SkyMoments.WishOf(thinker.Name) != null)
            DevicePieces.ShowCursor(DevicePieces.TalkCursor);
        else if (Parking.IsUnder(world))
            DevicePieces.ShowCursor(DevicePieces.GrabCursor);
        else if (SkyFrame.SkyAt(Game1.currentLocation, world, Game1.player) != null || GameKeepsakes.IsUnder(Game1.currentLocation, world, Game1.player))
            DevicePieces.ShowCursor(DevicePieces.LookCursor);
    }

    /// <summary>What belongs among the people of the map: it is sorted with them, so a tree can stand in front.</summary>
    private static void OnRenderedStep(object? sender, RenderedStepEventArgs e)
    {
        if (e.Step == StardewValley.Mods.RenderSteps.GlobalFade && Awake)
            FlightHost.DrawOverFade(e.SpriteBatch);
        if (e.Step != StardewValley.Mods.RenderSteps.World_Sorted || !Awake || Game1.currentLocation == null)
            return;
        Footprints.Draw(e.SpriteBatch);
        StarBirth.DrawGround(e.SpriteBatch);
        HandInHand.Draw(e.SpriteBatch, Game1.currentLocation);
        WardrobeModule.Draw(e.SpriteBatch, Game1.currentLocation);
        GameKeepsakes.Draw(e.SpriteBatch, Game1.currentLocation);
        TidyShow.DrawWorld(e.SpriteBatch, Game1.currentLocation);
        AirModule.Draw(e.SpriteBatch, Game1.currentLocation);
        GameHost.DrawWorld(e.SpriteBatch);
    }

    /// <summary>What floats over the world and the night does not darken.</summary>
    private static void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (Awake)
        {
            SkyShot.TakeIfAsked(e.SpriteBatch);     // first: the photo has only the world in it
            if (Game1.currentLocation != null)
            {
                SkyFrame.Shine(e.SpriteBatch, Game1.currentLocation, Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0);
                GameKeepsakes.DrawAbove(e.SpriteBatch, Game1.currentLocation);
            }
            AirModule.DrawAbove(e.SpriteBatch);
            CloudThought.Draw(e.SpriteBatch);
            DuoModule.Draw(e.SpriteBatch);
            GameHost.DrawAbove(e.SpriteBatch);
            FlightHost.DrawAbove(e.SpriteBatch);
            if (Game1.currentLocation != null && !GameHost.IsOn)
                OrderPost.DrawAlert(e.SpriteBatch);
            SkyShot.TakeIfAsked(e.SpriteBatch, playing: true);
        }
        CloudSpeech.Flush(e.SpriteBatch);
        if (!Awake || GameHost.HidesMap)
            return;
        MemoryTalk.Draw(e.SpriteBatch);
        TidyTalk.Draw(e.SpriteBatch);
        Offering.Draw(e.SpriteBatch);
        StarBirth.DrawWorld(e.SpriteBatch);
        DuoShow.Draw(e.SpriteBatch);
        DuoModule.TakeFace(e.SpriteBatch);
    }

    /// <summary>After the card and the other signs of the mod: the curtain of a game goes over all of them.</summary>
    [EventPriority(EventPriority.Low)]
    private static void OnRenderedHud(object? sender, RenderedHudEventArgs e)
    {
        CloudWheel.DrawLeaving(e.SpriteBatch);
        if (Awake && !GameHost.IsOn)
            StarBirth.DrawSign(e.SpriteBatch);
        SkyMenu.DrawLeaving(e.SpriteBatch);
        if (!Awake)
            return;
        if (!GameHost.IsOn && !FlightHost.IsOn)
            TidyShow.DrawNames(e.SpriteBatch);
        GameHost.DrawSigns(e.SpriteBatch);
        AirModule.DrawSigns(e.SpriteBatch);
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
        bool action = e.Button.IsActionButton();
        if ((action || e.Button.IsUseToolButton()) && StarBirth.SignAt(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)) is { } friend)
        {
            _helper.Input.Suppress(e.Button);
            SkyMenu.Open(friend.Name);
            return;
        }
        if (!action)
            return;
        // somebody offers to put your chests in order, or is at it
        if (TidyTalk.Answer(e.Cursor, IsFree(e.Cursor.AbsolutePixels)))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // somebody has just remembered something of the two of you
        if (MemoryTalk.Answer(e.Cursor, IsFree(e.Cursor.AbsolutePixels)))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // somebody goes by in a plane, and you wave at them
        if (Air.Ground.Overhead.Hail(e.Cursor.AbsolutePixels))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        // somebody asked for just what is in your hand
        if (OrderPost.TryHandOver(e.Cursor.AbsolutePixels, e.Cursor.GrabTile))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }

        if (Parking.Touch(e.Cursor.AbsolutePixels, e.Cursor.GrabTile))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }

        // with a gamepad the pointer is hidden and may have been left anywhere
        if (DevicePieces.WasMouseVisible
            && (CloudThought.At(e.Cursor.AbsolutePixels) is { } thinker && SkyMoments.AskAbout(thinker)
                || CloudSpeech.Enabled && IsFree(e.Cursor.AbsolutePixels) && TryPopCloud(e)))
        {
            _helper.Input.Suppress(e.Button);
            return;
        }
        string? sky = SkyFrame.SkyAt(Game1.currentLocation, e.Cursor.AbsolutePixels, Game1.player) ?? SkyFrame.SkyAt(Game1.currentLocation, e.Cursor.GrabTile * 64f + new Vector2(32f), Game1.player);
        if (sky != null)
        {
            _helper.Input.Suppress(e.Button);
            SkyMenu.Open(sky);
        }
        else if (DevicePieces.WasMouseVisible && GameKeepsakes.Touch(Game1.currentLocation, e.Cursor.AbsolutePixels, Game1.player, isTile: false)
                 || GameKeepsakes.Touch(Game1.currentLocation, e.Cursor.GrabTile * 64f + new Vector2(32f), Game1.player, isTile: true))
        {
            _helper.Input.Suppress(e.Button);
        }
    }

    /// <summary>Whether a click there means nothing else. A cloud never comes between the farmer and a neighbour, an animal, a chest, a door or a ripe crop.</summary>
    private static bool IsFree(Vector2 world)
    {
        GameLocation? place = Game1.currentLocation;
        if (place == null || DevicePieces.IsGameThingUnderCursor)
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
        var tile = new Vector2(MathF.Floor(world.X / 64f), MathF.Floor(world.Y / 64f));
        return !place.objects.ContainsKey(tile)
            && !(place.terrainFeatures.TryGetValue(tile, out var ground) && ground is StardewValley.TerrainFeatures.HoeDirt soil && soil.readyForHarvest());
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
        CloudWheel.Reset();
        LivingCard.Forget();
        CloudSpeech.Reset();
        CloudThought.Reset();
        TalkAmount.Forget();
        WalkTogether.Forget();
        SmoothSteps.Forget();
        HandInHand.Forget();
        Offering.Forget();
        Footprints.Forget();
        DuoModule.Forget();
        GameHost.Forget();
        AirModule.Forget();
        ShopRoom.Forget();
        OrderBook.Forget();
        OrderPost.Forget();
        SkyMoments.Forget();
        MemoryTalk.Forget();
        TidyModule.Forget();
        StarBirth.Forget();
        SkyTune.StopMusic();
        SkyInk.Forget();
        CloudMedallion.Forget();
        CloudVeil.Forget();
        CloudText.Forget();
        SkyDisc.Forget();
    }
}
