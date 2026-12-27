using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Memories;

/// <summary>
/// Sits in the last row while a scene is played, of the game or of any other mod, takes one photo of its best moment, and
/// tells the neighbor's book of memories about it when the lights come back.
/// </summary>
internal static class SceneWatch
{
    internal const int Every = 6;                   // ticks between looks

    private const double PatienceMs = 14000;        // a scene that never gets to its best moment has its photo anyway

    private sealed class Playing
    {
        public string Id = string.Empty, Place = string.Empty;
        public SceneOf? Scene;
        public string[] Commands = Array.Empty<string>();
        public int Moment = -1, Day, Time;
        public double Since;
        public bool IsShot;
        public string? Photo;
    }

    private static readonly PerScreen<Playing?> Now = new();

    private static double Clock => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Tick()
    {
        Event? scene = Game1.CurrentEvent;
        Playing? playing = Now.Value;
        if (playing != null && (scene == null || scene.id != playing.Id))
        {
            Now.Value = null;
            Keep(playing);
            playing = null;
        }
        if (scene == null || scene.isFestival || string.IsNullOrEmpty(scene.fromAssetName) || string.IsNullOrEmpty(scene.id))
            return;

        if (playing == null)
        {
            string place = Game1.currentLocation?.Name ?? string.Empty;
            Now.Value = playing = new Playing { Id = scene.id, Place = place, Scene = SceneIndex.Find(scene.id, scene.fromAssetName, place), Day = Game1.Date.TotalDays, Time = Game1.timeOfDay, Since = Clock };
        }
        if (playing.Scene is not { } known || playing.IsShot || scene.skipped)
            return;
        if (!ReferenceEquals(playing.Commands, scene.eventCommands))
        {
            // it has just begun, or it has taken another road
            playing.Commands = scene.eventCommands;
            playing.Moment = SceneIndex.BestMoment(scene.eventCommands, known.Who);
        }
        if ((playing.Moment >= 0 && scene.CurrentCommand >= playing.Moment || Clock - playing.Since > PatienceMs) && TogetherOptions.Current.StarPhotos)
            Shoot(playing, scene, known.Who);
    }

    private static void Shoot(Playing playing, Event scene, string name)
    {
        if (Game1.fadeToBlack || Game1.fadeToBlackAlpha > 0.05f || Game1.globalFade || scene.getActorByName(name) is not { } who || who.IsInvisible || !Utility.isOnScreen(who.Position, 0))
            return;
        playing.IsShot = true;
        Vector2 middle = who.getStandingPosition();
        if (scene.farmer is { } me && Vector2.Distance(me.getStandingPosition(), middle) < 330f)
            middle = (middle + me.getStandingPosition()) / 2f;
        SkyShot.AskScene(middle - new Vector2(0f, 40f), photo => playing.Photo = photo);
    }

    /// <summary>The scene is over: whoever it was about will remember it.</summary>
    private static void Keep(Playing playing)
    {
        Farmer me = Game1.player;
        if (!TogetherOptions.Current.Memories || playing.Scene is not { } scene || !me.eventsSeen.Contains(scene.Id))
            return;
        PastPage page = PastBook.Of(me, scene.Who);
        if (page.Find(Past.Scene, scene.Id) is { } old)
            page.Things.Remove(old);
        page.Things.Add(new Past
        {
            Kind = Past.Scene,
            Key = scene.Id,
            Place = playing.Place,
            Day = playing.Day,
            Time = playing.Time,
            Photo = playing.Photo != null ? PastBook.KeepPhoto(me, playing.Photo) : -1
        });
        PastBook.Keep(me, page);
        MemoryTalk.Refresh(scene.Who);
        ModEntry.ModMonitor?.Log($"[Memories] {scene.Who} will remember the scene {scene.Id} ({playing.Place}), {(playing.Photo != null ? "with" : "without")} a photo.", LogLevel.Trace);

        string? quote = SceneIndex.QuoteOf(scene);
        NpcActionExecutor.Instance?.RecordMemory(scene.Who, "The farmer and I lived a scene of our own that I will not forget." + (quote == null ? string.Empty : $" I said to them: \"{quote}\""));
    }

    internal static void Forget() => Now.ResetAllScreens();
}
