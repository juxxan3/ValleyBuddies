using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The window to the sky. Each image is painted away from the game while the last one is being shown, so the game never waits
/// for it. In a slow computer the dots become a little larger.
/// </summary>
internal sealed class FlightView : IDisposable
{
    private readonly Painter _painter = new();
    private readonly Scene _scene = new();
    private readonly Stopwatch _clock = new();
    private Texture2D? _page;
    private Task? _work;
    private Lens _coming;
    private int _dot, _extra, _slow;

    /// <summary>From where the image that is being shown was painted.</summary>
    public Lens Shown { get; private set; }

    public bool HasPage => _page != null;

    /// <summary>The painting took this long, in milliseconds.</summary>
    public double Took { get; private set; }

    /// <summary>The size of the window in real dots, without the zoom of the game.</summary>
    private static Point Window => new((int)MathF.Round(Game1.uiViewport.Width * Game1.options.uiScale), (int)MathF.Round(Game1.uiViewport.Height * Game1.options.uiScale));

    /// <summary>How many dots an image has now.</summary>
    public (int Wide, int Tall) Size
    {
        get
        {
            Point window = Window;
            float rows = TogetherOptions.Current.FlightDetail switch { TogetherOptions.DetailBig => 400f, TogetherOptions.DetailTiny => 1000f, _ => 640f };
            _dot = Math.Max(1, (int)MathF.Round(window.Y / rows)) + _extra;
            return (Math.Max(160, (window.X + _dot - 1) / _dot), Math.Max(100, (window.Y + _dot - 1) / _dot));
        }
    }

    /// <summary>A lens for this window. The height rules: in a wider screen more is seen, and not larger.</summary>
    public Lens Look(Vector3 eye, float heading, float pitch, float roll, float zoom, float stretch = 1f)
    {
        (int wide, int tall) = Size;
        return new Lens(eye.X, eye.Y, eye.Z, heading, pitch, roll, wide, tall, tall / 400f / (wide / Lens.Usual) * zoom, stretch);
    }

    /// <summary>An empty scene to fill; nothing while the last one is still being painted.</summary>
    public Scene? Begin()
    {
        Take();
        if (_work != null)
            return null;
        _scene.Clear();
        return _scene;
    }

    public void Paint()
    {
        _coming = _scene.Lens;
        _clock.Restart();
        _work = Task.Run(() =>
        {
            _painter.Paint(_scene);
            _clock.Stop();
        });
    }

    /// <summary>Paints it here and now: for the first one, behind the curtain.</summary>
    public void PaintNow()
    {
        Paint();
        _work!.Wait();
        Take();
    }

    /// <summary>What has been painted becomes a picture.</summary>
    public void Take()
    {
        if (_work is not { IsCompleted: true } done)
            return;
        _work = null;
        if (done.IsFaulted)
            throw new InvalidOperationException("The sky could not be painted.", done.Exception?.InnerException);
        Took = _clock.Elapsed.TotalMilliseconds;
        if (_page == null || _page.IsDisposed || _page.Width != _painter.Wide || _page.Height != _painter.Tall)
        {
            _page?.Dispose();
            _page = new Texture2D(Game1.graphics.GraphicsDevice, _painter.Wide, _painter.Tall);
        }
        _page.SetData(_painter.Sheet);
        Shown = _coming;
        // two seconds of late images are enough to know that this computer wants larger dots
        _slow = Took > 15.5 ? _slow + 1 : Math.Max(0, _slow - 2);
        if (_slow > 120 && _extra < 3)
            (_extra, _slow) = (_extra + 1, 0);
    }

    /// <summary>Over the whole world, in the coordinates of the world.</summary>
    public void Draw(SpriteBatch b)
    {
        if (_page == null)
            return;
        float times = Window.Y / (float)Game1.viewport.Height, dot = Math.Max(Game1.viewport.Width / (float)_page.Width, Game1.viewport.Height / (float)_page.Height);
        if (times > 0f && MathF.Abs(_dot / times - dot) < dot * 0.02f)
            dot = _dot / times;
        b.Draw(_page, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, dot, SpriteEffects.None, 1f);
    }

    /// <summary>The same behind the signs of a menu, in the coordinates of the screen.</summary>
    public void DrawInMenu(SpriteBatch b)
    {
        if (_page == null)
            return;
        float times = Math.Max(0.1f, Game1.options.uiScale), dot = Math.Max(Game1.uiViewport.Width / (float)_page.Width, Game1.uiViewport.Height / (float)_page.Height);
        if (MathF.Abs(_dot / times - dot) < dot * 0.02f)
            dot = _dot / times;
        b.Draw(_page, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, dot, SpriteEffects.None, 1f);
    }

    /// <summary>Where a point of the sky is on the screen, for the signs; nothing when it is behind.</summary>
    public Vector3? ToScreen(Vector3 at)
    {
        if (_page == null || Shown.Spot(at.X, at.Y, at.Z) is not { } spot)
            return null;
        float dot = Game1.uiViewport.Height / (float)Shown.Tall;
        return new Vector3(spot.X * dot, spot.Y * dot, spot.Z);
    }

    /// <summary>The point of the valley, at a height, that is under a point of the screen; nothing when there is only sky.</summary>
    public Vector2? ToGround(Vector2 screen, float high)
    {
        float dot = Game1.uiViewport.Height / (float)Math.Max(1, Shown.Tall);
        return _page == null ? null : Shown.Ground(screen.X / dot, screen.Y / dot, high);
    }

    /// <summary>How far is what is painted there, to know whether something is hidden.</summary>
    public float DeepAt(Vector2 screen)
    {
        float dot = Game1.uiViewport.Height / (float)Math.Max(1, Shown.Tall);
        return _work == null ? _painter.DeepAt((int)(screen.X / dot), (int)(screen.Y / dot)) : 0f;
    }

    public void Dispose()
    {
        try
        {
            _work?.Wait();
        }
        catch (AggregateException ex)
        {
            ModEntry.ModMonitor?.Log($"[Air] The last image was left unfinished: {ex.InnerException?.Message}", StardewModdingAPI.LogLevel.Trace);
        }
        _work = null;
        _page?.Dispose();
        _page = null;
    }
}
