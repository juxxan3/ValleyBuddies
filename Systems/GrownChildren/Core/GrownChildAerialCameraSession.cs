using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Shared contract implemented by every aerial camera menu (Ranch/Estate building placement,
/// Mini-Farm zone picker, Territory bounds picker, Inspect-only camera, and any future profession camera)
/// so GrownChildrenModuleHost guarantees 100% idempotent camera/HUD/zoom restoration on ANY menu exit.
/// </summary>
public interface IGrownChildAerialCameraMenu
{
    void EnsureCameraRestored();
}

/// <summary>
/// Modular, ref-counted aerial camera session shared across all grown-child professions and aerial menus.
/// Captures the true pre-aerial camera, location, HUD, viewportFreeze, and zoom state once on outermost entry
/// and restores everything cleanly in the exact SDV 1.6 order (location -> HUD/viewportFreeze -> zoom/window
/// -> DayTimeMoneyBox layout -> player viewport -> player control -> Family HUD button state).
/// Zero Harmony patches, zero Game1.ticks, PC / Gamepad / Android safe.
/// </summary>
public sealed class GrownChildAerialCameraSession
{
    private static int _activeSessions;
    private static GameLocation? _outerSavedLocation;
    private static string? _outerSavedViewingLocation;
    private static bool _outerSavedDisplayFarmer = true;
    private static bool _outerSavedDisplayHUD = true;
    private static bool _outerSavedViewportFreeze;
    private static xTile.Dimensions.Location _outerSavedViewportLocation;
    private static float _outerSavedDesiredZoom = 1f;
    private static bool _outerSwitchedLocation;

    private readonly Farmer? _owner;
    private readonly GameLocation _targetLoc;
    private bool _restored;

    public bool IsRestored => _restored;

    public GrownChildAerialCameraSession(Farmer? owner, GameLocation targetLoc)
    {
        _owner = owner ?? Game1.player;
        _targetLoc = targetLoc ?? throw new ArgumentNullException(nameof(targetLoc));

        if (_activeSessions == 0)
        {
            _outerSavedLocation = Game1.currentLocation;
            _outerSavedViewingLocation = Game1.player?.viewingLocation.Value;
            _outerSavedDisplayFarmer = Game1.displayFarmer;
            _outerSavedDisplayHUD = Game1.displayHUD || !Game1.eventUp;
            _outerSavedViewportFreeze = Game1.viewportFreeze && Game1.eventUp;
            _outerSavedViewportLocation = Game1.viewport.Location;
            _outerSavedDesiredZoom = Game1.options != null && Game1.options.desiredBaseZoomLevel > 0.1f
                ? Game1.options.desiredBaseZoomLevel
                : 1f;
            _outerSwitchedLocation = false;
        }
        _activeSessions++;

        if (!ReferenceEquals(Game1.currentLocation, _targetLoc))
        {
            if (!ReferenceEquals(_outerSavedLocation, _targetLoc))
                _outerSwitchedLocation = true;
            try { Game1.currentLocation?.cleanupBeforePlayerExit(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }
            Game1.currentLocation = _targetLoc;
            if (Game1.player != null)
                Game1.player.viewingLocation.Value = _targetLoc.NameOrUniqueName;
            try { _targetLoc.resetForPlayerEntry(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }
            Game1.displayFarmer = false;
        }

        Game1.displayHUD = false;
        Game1.viewportFreeze = true;
    }

    public void ApplyZoom(float zoom)
    {
        if (_restored)
            return;

        try
        {
            if (Game1.options != null)
                Game1.options.desiredBaseZoomLevel = zoom;
            Game1.game1?.refreshWindowSettings();
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }
    }

    public void Restore()
    {
        if (_restored)
            return;
        _restored = true;

        _activeSessions = Math.Max(0, _activeSessions - 1);
        if (_activeSessions > 0)
            return;

        bool worldAlive = Context.IsWorldReady && Game1.player != null;

        // 1. Restore original location & farmer visibility FIRST so refreshWindowSettings/DayTimeMoneyBox align cleanly.
        if (worldAlive && _outerSwitchedLocation && _outerSavedLocation != null && !ReferenceEquals(Game1.currentLocation, _outerSavedLocation))
        {
            try { Game1.currentLocation?.cleanupBeforePlayerExit(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }
            Game1.currentLocation = _outerSavedLocation;
            Game1.player!.viewingLocation.Value = _outerSavedViewingLocation;
            try { _outerSavedLocation.resetForPlayerEntry(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }
            Game1.displayFarmer = _outerSavedDisplayFarmer;
        }
        else
        {
            if (worldAlive && Game1.player!.viewingLocation.Value != _outerSavedViewingLocation)
                Game1.player.viewingLocation.Value = _outerSavedViewingLocation;
            Game1.displayFarmer = _outerSavedDisplayFarmer;
        }

        // 2. Restore HUD & viewportFreeze BEFORE refreshing window/UI viewports so HUD elements recalculate immediately.
        Game1.viewportFreeze = Game1.eventUp && _outerSavedViewportFreeze;
        Game1.displayHUD = !Game1.eventUp || _outerSavedDisplayHUD;

        // 3. Restore original player zoom level & refresh SDV viewports + DayTimeMoneyBox clock/quest/zoom bounds.
        try
        {
            if (Game1.options != null && _outerSavedDesiredZoom > 0.1f)
                Game1.options.desiredBaseZoomLevel = _outerSavedDesiredZoom;
            Game1.game1?.refreshWindowSettings();
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }

        try
        {
            var uiBounds = new Rectangle(0, 0, Math.Max(640, Game1.uiViewport.Width), Math.Max(480, Game1.uiViewport.Height));
            Game1.dayTimeMoneyBox?.gameWindowSizeChanged(uiBounds, uiBounds);
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }

        // 4. Re-center viewport cleanly on the saved indoor viewport or farmer standing position.
        if (worldAlive)
        {
            try
            {
                if (_outerSwitchedLocation)
                {
                    Game1.viewport.Location = _outerSavedViewportLocation;
                }
                else if (Game1.player != null)
                {
                    Vector2 center = Game1.player.getStandingPosition();
                    Game1.viewport.X = (int)Math.Round(center.X - Game1.viewport.Width / 2f);
                    Game1.viewport.Y = (int)Math.Round(center.Y - Game1.viewport.Height / 2f);
                }
                Game1.clampViewportToGameMap();
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][AerialCamera] Camera enter/restore step failed: {vbEx.Message}", LogLevel.Warn); }

            NpcActionExecutor.EnsurePlayerControlReleased(_owner, Game1.currentLocation, forceWhileMenuClosing: true, allowForceCanMove: true);
            ScheduleDeferredRelease(_owner, 0);
        }

        // 5. Clear stale Family HUD cached bounds & child cache so the button draws & responds on the very first post-exit frame.
        GrownChildFamilyStatusService.Instance.InvalidateHudLayoutCache();
        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        _outerSavedLocation = null;
        _outerSavedViewingLocation = null;
        _outerSwitchedLocation = false;
    }

    /// <summary>
    /// The release in <see cref="Restore"/> is skipped while the screen is fading or warping (for example when the
    /// camera menu closes on the first frames of a new day). Retry a few times so the farmer never stays without control.
    /// </summary>
    private static void ScheduleDeferredRelease(Farmer? owner, int attempt)
    {
        Farmer? f = owner ?? Game1.player;
        if (f == null || f.CanMove || attempt >= 8 || !f.IsLocalPlayer)
            return;

        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || _activeSessions > 0)
                return;
            if (Game1.activeClickableMenu != null || Game1.eventUp || Game1.CurrentEvent != null || Game1.currentMinigame != null)
                return;
            Farmer? p = owner ?? Game1.player;
            if (p == null || p.CanMove)
                return;
            NpcActionExecutor.EnsurePlayerControlReleased(p, Game1.currentLocation, forceWhileMenuClosing: true, allowForceCanMove: true);
            if (!p.CanMove)
                ScheduleDeferredRelease(owner, attempt + 1);
        }, 250);
    }

    public static void ResetOnReturnToTitle()
    {
        _activeSessions = 0;
        _outerSavedLocation = null;
        _outerSavedViewingLocation = null;
        _outerSavedDisplayFarmer = true;
        _outerSavedDisplayHUD = true;
        _outerSavedViewportFreeze = false;
        _outerSavedDesiredZoom = 1f;
        _outerSwitchedLocation = false;
    }
}
