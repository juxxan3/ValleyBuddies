using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Netcode;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Mods;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// Whoever walks glued to you makes way for your click. The game asks the people first, and only then the door, the chest,
/// the crop or the tool; that is fine with somebody who crosses your path, but not with a hand that you are holding. So the
/// world answers first, and the companion only gets the click when it was for them.
/// </summary>
internal static class MakeWay
{
    private const float Reach = 200f;                               // pixels: farther than this nobody is in the way
    private const int FirstWaitMs = 250, NextWaitMs = 100;          // how the game repeats a button that is held down

    /// <summary>Where they are while the game looks for what you have touched.</summary>
    private static readonly Vector2 Nowhere = new(-64000f, -64000f);

    // The game of a phone has another way to feel a finger: whatever is missing there leaves this turned off, and nothing else.
    private static Func<KeyboardState, MouseState, GamePadState, bool>? _press;
    private static Func<bool>? _use;
    private static FieldInfo? _pressWait, _useWait, _spot, _stowed;
    private static IModHelper _helper = null!;

    private static readonly List<NPC> Near = new();
    private static readonly List<(NPC Who, Vector2 Spot)> Gone = new();
    private static bool _isForPointer;

    internal static bool IsOn { get; private set; }

    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        if (Constants.TargetPlatform == GamePlatform.Android)
            return;
        const BindingFlags Shared = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo? press = typeof(Game1).GetMethod("pressActionButton", Shared, new[] { typeof(KeyboardState), typeof(MouseState), typeof(GamePadState) });
        MethodInfo? use = typeof(Game1).GetMethod("pressUseToolButton", Shared, Type.EmptyTypes);
        _pressWait = typeof(Game1).GetField("rightClickPolling", Shared);
        _useWait = typeof(Game1).GetField("mouseClickPolling", Shared);
        _spot = typeof(NetFieldBase<Vector2, NetVector2>).GetField("value", Own);
        _stowed = typeof(Farmer).GetField("_itemStowed", Own);
        if (press?.ReturnType != typeof(bool) || use?.ReturnType != typeof(bool) || _spot?.FieldType != typeof(Vector2)
            || _pressWait?.FieldType != typeof(int) || _useWait?.FieldType != typeof(int) || _stowed?.FieldType != typeof(bool))
        {
            monitor.Log("This version of the game feels the buttons in another way, so companions do not make way for the clicks.", LogLevel.Trace);
            return;
        }
        _press = press.CreateDelegate<Func<KeyboardState, MouseState, GamePadState, bool>>();
        _use = use.CreateDelegate<Func<bool>>();
        IsOn = true;
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.GameLoop.UpdateTicking += OnUpdateTicking;
        helper.Events.Display.RenderingStep += OnRenderingStep;
        helper.Events.Display.RenderedStep += OnRenderedStep;
    }

    // ------------------------------------------------------------------ the two moments of a button
    /// <summary>After everybody else who listens to the buttons, and just before the game does.</summary>
    [EventPriority(EventPriority.Low)]
    private static void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        bool isAction = e.Button.IsActionButton();
        if (!isAction && !e.Button.IsUseToolButton() || PhoneScreen.IsTap(e.Button) || _helper.Input.IsSuppressed(e.Button) || !IsFree() || !AreNear())
            return;
        Click click = Click.Now(e.Cursor);
        if (isAction ? Press(click) : Use(click))
            Handled(isAction);
    }

    /// <summary>A button that is held down goes on pressing by itself: it never opens anything of the companion's, nor gives them a thing.</summary>
    private static void OnUpdateTicking(object? sender, UpdateTickingEventArgs e)
    {
        BackFromPointer();          // if something broke while the pointer was being drawn, nobody stays out there
        if (!Context.IsWorldReady || PhoneScreen.IsTouch || !IsFree())
            return;                 // a finger that stays down is to walk
        bool isAction = IsHeld(Buttons.A, Game1.options.actionButton, isRight: true), isTool = IsHeld(Buttons.X, Game1.options.useToolButton, isRight: false);
        if (!isAction && !isTool)
            return;
        int step = Math.Max(17, Game1.currentGameTime?.ElapsedGameTime.Milliseconds ?? 17);
        // a gamepad counts its button twice
        bool pressesNow = isAction && (int)_pressWait!.GetValue(null)! <= step * 2, usesNow = isTool && (int)_useWait!.GetValue(null)! + step > FirstWaitMs;
        if (!pressesNow && !usesNow || !AreNear())
            return;
        Click click = Click.Now(_helper.Input.GetCursorPosition());
        if (pressesNow && IsInTheWay(click, isTool: false))
        {
            _pressWait!.SetValue(null, NextWaitMs + step * 2);
            Aside(static () => _press!(Game1.GetKeyboardState(), Game1.input.GetMouseState(), Game1.input.GetGamePadState()));
        }
        else if (usesNow && !Game1.player.UsingTool && IsInTheWay(click, isTool: true))
        {
            _useWait!.SetValue(null, NextWaitMs - step);
            if (Game1.player.CurrentTool is not FishingRod { UpgradeLevel: > 0 })
                Aside(UseTool);
        }
    }

    /// <summary>The game sees the button as one that was already down, so it does not press it again.</summary>
    private static void Handled(bool isAction)
    {
        Game1.oldMouseState = Game1.input.GetMouseState();
        Game1.oldKBState = Game1.GetKeyboardState();
        Game1.oldPadState = Game1.input.GetGamePadState();
        if (isAction)
            _pressWait!.SetValue(null, FirstWaitMs);
        else
            _useWait!.SetValue(null, 0);
    }

    // ------------------------------------------------------------------ what a click is for
    private readonly record struct Click(Vector2 Tile, Vector2 World, bool ByMouse)
    {
        /// <summary>The same tile that the game is going to look at.</summary>
        internal static Click Now(ICursorPosition cursor)
        {
            Vector2 world = cursor.AbsolutePixels;
            var tile = new Vector2((int)(world.X / 64f), (int)(world.Y / 64f));
            bool byMouse = DevicePieces.WasMouseVisible && DevicePieces.IsCursorShown && Utility.tileWithinRadiusOfPlayer((int)tile.X, (int)tile.Y, 1, Game1.player);
            return new Click(byMouse ? tile : Game1.player.GetGrabTile(), world, byMouse);
        }
    }

    /// <summary>The button to talk, to open and to pick up. True when there is nothing left for the game to do with it.</summary>
    private static bool Press(Click click)
    {
        Farmer me = Game1.player;
        if (me.IsSitting() || !IsInTheWay(click, isTool: false))
            return false;
        if (AimedAt(click) is { } friend && !me.isRidingHorse())
        {
            if (TryTheWorld(click, friend))
                return true;
            Touch(friend, isAction: true);
            return true;
        }

        bool isFree = Aside(static () => _press!(Game1.GetKeyboardState(), Game1.input.GetMouseState(), Game1.input.GetGamePadState()));
        // without a pointer there is no other way to call somebody who stands at your side
        if (isFree && !click.ByMouse && me.ActiveObject == null && !me.isRidingHorse() && IsFree() && ClosestIn(click) is { } neighbor)
            Touch(neighbor, isAction: true);
        return true;
    }

    /// <summary>The button of the tools. True when there is nothing left for the game to do with it.</summary>
    private static bool Use(Click click)
    {
        Farmer me = Game1.player;
        if (!CanUse(me) || !IsInTheWay(click, isTool: true))
            return false;
        if (click.ByMouse && AimedAt(click) is { } friend && !me.isRidingHorse())
        {
            if (me.ActiveObject != null)
            {
                if (!TryTheWorld(click, friend))
                    Touch(friend, isAction: false);
                return true;
            }
            // with a tool in hand they are only called when there is nothing there to work on
            if (me.CurrentTool is { } tool and not (MeleeWeapon or FishingRod or Slingshot) && !HasWork(me.currentLocation, click.Tile, tool))
            {
                Touch(friend, isAction: false);
                return true;
            }
        }
        Aside(UseTool);
        return true;
    }

    /// <summary>What the game does with that button, in the same order.</summary>
    private static bool UseTool()
    {
        Farmer me = Game1.player;
        if (!CanUse(me))
            return false;
        if (me.CurrentTool != null && (me.CurrentTool is not MeleeWeapon || DevicePieces.JustLeftClicked()))
            DevicePieces.FireTool(me);
        return _use!();
    }

    private static bool CanUse(Farmer me) => !me.isEating && (me.CurrentTool is MeleeWeapon || !me.UsingTool && me.CanMove);

    /// <summary>The click is on them, but there may be something under or behind them that matters more.</summary>
    private static bool TryTheWorld(Click click, NPC friend)
    {
        Farmer me = Game1.player;
        GameLocation place = me.currentLocation;
        if (HasSomething(place, click, friend) && Aside(() => DevicePieces.TryToCheckAt(click.Tile, me)))
            return true;
        if (me.ActiveObject is not { } held || !held.isPlaceable())
            return false;
        int x = (int)click.Tile.X * 64 + 32, y = (int)click.Tile.Y * 64 + 32;
        return Aside(() => Utility.playerCanPlaceItemHere(place, held, x, y, me) && Utility.tryToPlaceItem(place, held, x, y));
    }

    /// <summary>It was for them.</summary>
    private static void Touch(NPC friend, bool isAction)
    {
        Farmer me = Game1.player;
        TalkAmount.Answering();
        if (Offering.Takes(friend, me))
            return;
        if (!isAction && me.CurrentTool == null && me.ActiveObject == null)
            return;
        if (friend.checkAction(me, me.currentLocation) && me.CanMove && !me.UsingTool)
        {
            me.faceGeneralDirection(friend.getStandingPosition());
            me.Halt();
        }
    }

    /// <summary>They are talked to as if there were nothing in your hands.</summary>
    internal static void Talk(NPC friend, Farmer me)
    {
        object kept = _stowed!.GetValue(me)!;
        _stowed.SetValue(me, true);
        try
        {
            friend.checkAction(me, me.currentLocation);
        }
        finally
        {
            _stowed.SetValue(me, kept);
        }
    }

    // ------------------------------------------------------------------ who is in the way
    private static bool IsFree() =>
        ModEntry.Config.EnableMod && ValleyBuddies.Utilities.Moment.IsFree && !Game1.eventUp && !Game1.paused && !Game1.fadeToBlack && Game1.pauseTime <= 0f && Game1.farmEvent == null
        && Game1.currentMinigame == null && Game1.player.freezePause <= 0 && Game1.chatBox?.isActive() != true && !GameHost.IsOn && !FlightHost.IsOn && !PhotoStudio.Busy && !IsOverTheScreen();

    /// <summary>The toolbar, the clock and the like get their clicks before the world.</summary>
    private static bool IsOverTheScreen()
    {
        if (!DevicePieces.WasMouseVisible)
            return false;
        int x = Game1.getMouseX(ui_scale: true), y = Game1.getMouseY(ui_scale: true);
        foreach (StardewValley.Menus.IClickableMenu menu in Game1.onScreenMenus)
        {
            if (menu.isWithinBounds(x, y))
                return true;
        }
        return false;
    }

    /// <summary>Whether somebody who walks with a farmer is around you.</summary>
    private static bool AreNear()
    {
        Near.Clear();
        Farmer me = Game1.player;
        if (me.currentLocation == null)
            return false;
        foreach (NPC who in me.currentLocation.characters)
        {
            if (Vector2.DistanceSquared(who.Position, me.Position) < Reach * Reach && IsWithSomebody(who))
                Near.Add(who);
        }
        return Near.Count > 0;
    }

    private static bool IsWithSomebody(NPC who) => who.IsVillager && !who.IsInvisible && !who.isSleeping.Value && NpcActionExecutor.Instance?.IsManagedCompanion(who.Name) == true;

    /// <summary>Whether the game would find one of them where it is going to look: the tile, those over and under it, and yours.</summary>
    private static bool IsInTheWay(Click click, bool isTool)
    {
        foreach (NPC who in Near)
        {
            if (IsThere(who, click, isTool))
                return true;
        }
        return false;
    }

    private static bool IsThere(NPC who, Click click, bool isTool)
    {
        Rectangle feet = who.GetBoundingBox();
        for (int down = -1; down <= 1; down++)
        {
            if (feet.Intersects(Square(click.Tile + new Vector2(0f, down))))
                return true;
        }
        Farmer me = Game1.player;
        if (feet.Intersects(Square(me.Tile)) || feet.Intersects(Square(me.Tile + new Vector2(0f, 1f))))
            return true;
        return isTool && me.CurrentTool != null && feet.Intersects(Utility.getRectangleCenteredAt(me.GetToolLocation(), 64));
    }

    private static Rectangle Square(Vector2 tile) => new((int)tile.X * 64, (int)tile.Y * 64, 64, 64);

    /// <summary>Who the click is for: the one under the pointer, or the one in front of your eyes when there is no pointer.</summary>
    private static NPC? AimedAt(Click click)
    {
        // where they have been told not to answer, a click goes through them
        if (ModEntry.Config.DisableCompanionMenuInMines && NpcActionExecutor.IsUndergroundDangerLocation(Game1.currentLocation))
            return null;
        NPC? best = null;
        float closest = float.MaxValue;
        Vector2 mine = Game1.player.getStandingPosition();
        foreach (NPC who in Near)
        {
            Vector2 away = who.getStandingPosition() - mine;
            if (click.ByMouse ? !IsBody(who, click.World) : !IsInFront(away, Game1.player.FacingDirection))
                continue;
            // of two bodies under the pointer, the one that is drawn in front
            float distance = click.ByMouse ? -who.Position.Y : away.LengthSquared();
            if (distance < closest)
                (best, closest) = (who, distance);
        }
        return best;
    }

    /// <summary>The body as it is seen, without the air around the drawing.</summary>
    private static bool IsBody(NPC who, Vector2 world)
    {
        Vector2 at = who.Position + new Vector2(who.drawOffset.X, who.drawOffset.Y + who.yJumpOffset);
        float tall = Math.Min(128f, (who.Sprite?.SpriteHeight ?? 32) * 4f);
        return world.X >= at.X + 4f && world.X < at.X + 60f && world.Y >= at.Y + 64f - tall + 20f && world.Y < at.Y + 60f;
    }

    private static bool IsInFront(Vector2 away, int facing)
    {
        float ahead = facing switch { 0 => -away.Y, 1 => away.X, 2 => away.Y, _ => -away.X }, aside = facing is 0 or 2 ? MathF.Abs(away.X) : MathF.Abs(away.Y);
        return ahead > 14f && ahead < 112f && aside <= ahead;
    }

    private static NPC? ClosestIn(Click click)
    {
        NPC? best = null;
        float closest = float.MaxValue;
        foreach (NPC who in Near)
        {
            float distance = Vector2.DistanceSquared(who.Position, Game1.player.Position);
            if (distance < closest && IsThere(who, click, isTool: false))
                (best, closest) = (who, distance);
        }
        return best;
    }

    // ------------------------------------------------------------------ what else there is
    /// <summary>Whether that tile has something that a farmer would want to touch. A seat or a tree does not count: they are talking to somebody.</summary>
    private static bool HasSomething(GameLocation place, Click click, NPC friend)
    {
        Rectangle square = Square(click.Tile);
        int x = (int)click.Tile.X, y = (int)click.Tile.Y;
        foreach (Farmer other in place.farmers)
        {
            if (!other.IsLocalPlayer && other.GetBoundingBox().Intersects(square))
                return true;
        }
        foreach (NPC other in place.characters)
        {
            if (!other.IsInvisible && !other.IsMonster && !Near.Contains(other) && other.GetBoundingBox().Intersects(square))
                return true;
        }
        foreach (FarmAnimal animal in place.animals.Values)
        {
            if (!animal.wasPet.Value && animal.GetCursorPetBoundingBox().Intersects(square))
                return true;
        }
        if (place.objects.TryGetValue(click.Tile, out StardewValley.Object? thing))
            return thing is not Fence fence || !fence.isGate.Value || !friend.GetBoundingBox().Intersects(square);    // nobody shuts a gate on them
        if (place.terrainFeatures.TryGetValue(click.Tile, out TerrainFeature? ground)
            && ground is HoeDirt soil && soil.readyForHarvest() || ground is FruitTree { fruit.Count: > 0 } || ground is Bush tea && tea.readyForHarvest())
        {
            return true;
        }
        if (place.largeTerrainFeatures != null)
        {
            foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
            {
                if (large is Bush bush && bush.getBoundingBox().Intersects(square) && bush.readyForHarvest())
                    return true;
            }
        }
        foreach (var building in place.buildings)
        {
            if (building.isActionableTile(x, y, Game1.player))
                return true;
        }
        foreach (MapSeat seat in place.mapSeats)
        {
            if (seat.OccupiesTile(x, y))
                return false;
        }
        foreach (Furniture furniture in place.furniture)
        {
            if (furniture.boundingBox.Value.Contains(x * 64 + 32, y * 64 + 32) && furniture.furniture_type.Value != Furniture.rug)
                return furniture is not BedFurniture && furniture.GetSeatCapacity() <= 0;
        }
        return place.doesTileHaveProperty(x, y, "Action", "Buildings") != null || place.getTileIndexAt(x, y, "Buildings") != -1;
    }

    /// <summary>Whether this tool has something to do there.</summary>
    private static bool HasWork(GameLocation place, Vector2 tile, Tool tool)
    {
        int x = (int)tile.X, y = (int)tile.Y;
        if (place.objects.ContainsKey(tile) || place.terrainFeatures.ContainsKey(tile) || tool is Hoe && place.doesTileHaveProperty(x, y, "Diggable", "Back") != null)
            return true;
        if (tool is WateringCan or Pan && (place.isWaterTile(x, y) || place.CanRefillWateringCanOnTile(x, y)))
            return true;
        foreach (ResourceClump clump in place.resourceClumps)
        {
            if (clump.occupiesTile(x, y))
                return true;
        }
        if (place.largeTerrainFeatures != null)
        {
            foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
            {
                if (large.getBoundingBox().Intersects(Square(tile)))
                    return true;
            }
        }
        if (tool is MilkPail or Shears)
        {
            foreach (FarmAnimal animal in place.animals.Values)
            {
                if (animal.GetHarvestBoundingBox().Intersects(Square(tile)))
                    return true;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ making way
    /// <summary>
    /// For as long as <paramref name="press"/> runs, the game does not find them anywhere. They do not move: it is over before
    /// anything is drawn, and the other players are not told, because there is nothing to tell.
    /// </summary>
    private static bool Aside(Func<bool> press)
    {
        StepAside();
        try
        {
            return press();
        }
        finally
        {
            ComeBack();
        }
    }

    private static void StepAside()
    {
        ComeBack();
        foreach (NPC who in Near)
        {
            Gone.Add((who, who.position.Field.Value));
            _spot!.SetValue(who.position.Field, Nowhere);
        }
    }

    private static void ComeBack()
    {
        foreach ((NPC who, Vector2 spot) in Gone)
        {
            if (who.position.Field.Value == Nowhere)
                _spot!.SetValue(who.position.Field, spot);
        }
        Gone.Clear();
    }

    private static bool IsHeld(Buttons pad, InputButton[] keys, bool isRight)
    {
        MouseState mouse = Game1.input.GetMouseState();
        return (isRight ? mouse.RightButton : mouse.LeftButton) == ButtonState.Pressed
            || Game1.isOneOfTheseKeysDown(Game1.GetKeyboardState(), keys)
            || Game1.options.gamepadControls && Game1.input.GetGamePadState().IsButtonDown(pad);
    }

    // ------------------------------------------------------------------ the picture of the pointer
    /// <summary>
    /// The pointer tells what the click is going to do, and the game chooses its picture while it draws it. So they make way
    /// then too, and over the door that they are hiding there is a hand and not a word balloon.
    /// </summary>
    private static void OnRenderingStep(object? sender, RenderingStepEventArgs e)
    {
        if (e.Step != RenderSteps.Overlays || !Context.IsWorldReady || !IsFree() || !DevicePieces.WasMouseVisible || !AreNear())
            return;
        Vector2 world = _helper.Input.GetCursorPosition().AbsolutePixels;
        var click = new Click(new Vector2((int)(world.X / 64f), (int)(world.Y / 64f)), world, ByMouse: true);
        if (IsInTheWay(click, isTool: false) && (AimedAt(click) is not { } friend || HasSomething(Game1.currentLocation, click, friend)))
        {
            StepAside();
            _isForPointer = true;
        }
    }

    private static void OnRenderedStep(object? sender, RenderedStepEventArgs e)
    {
        if (e.Step == RenderSteps.Overlays)
            BackFromPointer();
    }

    private static void BackFromPointer()
    {
        if (!_isForPointer)
            return;
        _isForPointer = false;
        ComeBack();
    }

    // ------------------------------------------------------------------ for the others
    /// <summary>Whether a click there is for this companion and not for something under or behind them. Whoever is far away has nothing to do with this.</summary>
    internal static bool IsFor(NPC who, ICursorPosition cursor)
    {
        if (!IsOn || !AreNear() || !Near.Contains(who))
            return true;
        Click click = Click.Now(cursor);
        return ReferenceEquals(AimedAt(click), who) && !HasSomething(Game1.currentLocation, click, who);
    }

    /// <summary>The companion that somebody means without touching anybody: the one under the pointer, or the closest.</summary>
    internal static NPC? Choose()
    {
        if (!AreNear())
            return null;
        Click click = Click.Now(_helper.Input.GetCursorPosition());
        if (AimedAt(click) is { } aimed)
            return aimed;
        NPC? best = null;
        float closest = float.MaxValue;
        foreach (NPC who in Near)
        {
            float distance = Vector2.DistanceSquared(who.Position, Game1.player.Position);
            if (distance < closest)
                (best, closest) = (who, distance);
        }
        return best;
    }
}
