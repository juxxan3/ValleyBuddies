using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The sky of a flight: the one of the hour, the season and the weather of the place that is underneath. When any of them
/// changes, the new sky comes little by little over the old one.
/// </summary>
internal sealed class Heavens
{
    /// <summary>How long a change of sky takes, in seconds.</summary>
    private const float Change = 7f;

    private static readonly Dictionary<(SkyMood, int), Task<Skyline>> Painted = new();

    private (SkyMood Mood, int Season) _now, _next;
    private float _turn;

    public AirKind Air { get; private set; }

    public SkyMood Mood => _turn > 0.5f ? _next.Mood : _now.Mood;

    public Heavens(GameLocation place)
    {
        _now = _next = Over(place);
        Air = AirOf(place, _now.Mood);
        _ = Of(_now);
    }

    /// <summary>A sky that is always the same, wherever one is.</summary>
    public Heavens(SkyMood mood, int season)
    {
        _now = _next = (mood, season);
        _ = Of(_now);
    }

    /// <summary>The paintings are heavy: they are let go when nobody flies.</summary>
    public static void Forget()
    {
        lock (Painted)
            Painted.Clear();
    }

    private static Task<Skyline> Of((SkyMood Mood, int Season) which)
    {
        lock (Painted)
        {
            if (!Painted.TryGetValue(which, out Task<Skyline>? work))
                Painted[which] = work = Task.Run(() => new Skyline(which.Mood, which.Season));
            return work;
        }
    }

    /// <summary>Whether the sky of now is painted.</summary>
    public bool Ready => Of(_now).IsCompleted;

    private static int Minutes(int time) => time / 100 * 60 + time % 100;

    /// <summary>The sky that a place has right now.</summary>
    public static (SkyMood Mood, int Season) Over(GameLocation place)
    {
        int now = Minutes(Game1.timeOfDay), dusk = Minutes(Game1.getStartingToGetDarkTime(place)), night = Minutes(Game1.getTrulyDarkTime(place)), season = (int)place.GetSeason();
        if (now >= night - 20)
            return (LocationClimateHelper.IsRainingEffectively(place) || LocationClimateHelper.IsLightningEffectively(place) || LocationClimateHelper.IsSnowingEffectively(place) ? SkyMood.Murk : SkyMood.Night, season);
        if (LocationClimateHelper.IsLightningEffectively(place))
            return (SkyMood.Storm, season);
        if (LocationClimateHelper.IsRainingEffectively(place))
            return (SkyMood.Rain, season);
        if (LocationClimateHelper.IsSnowingEffectively(place))
            return (SkyMood.Snow, season);
        return (now < 7 * 60 + 30 ? SkyMood.Dawn : now >= dusk + 20 ? SkyMood.Dusk : now >= dusk - 80 ? SkyMood.Gold : SkyMood.Day, season);
    }

    private static AirKind AirOf(GameLocation place, SkyMood mood)
    {
        if (LocationClimateHelper.IsRainingEffectively(place) || LocationClimateHelper.IsLightningEffectively(place))
            return AirKind.Rain;
        if (LocationClimateHelper.IsSnowingEffectively(place))
            return AirKind.Snow;
        if (place.InDesertContext())
            return AirKind.Sand;
        Season season = place.GetSeason();
        if (mood == SkyMood.Night && season is Season.Spring or Season.Summer)
            return AirKind.Fireflies;
        return season switch { Season.Spring => AirKind.Petals, Season.Summer => AirKind.Seeds, Season.Fall => AirKind.Leaves, _ => AirKind.Flakes };
    }

    /// <param name="place">The place whose sky is seen.</param>
    public void Step(GameLocation place, float dt)
    {
        (SkyMood, int) wanted = Over(place);
        if (_next == _now)
        {
            if (wanted == _now)
                return;
            _next = wanted;
            _turn = 0f;
        }
        if (!Of(_next).IsCompleted)
            return;
        _turn += dt / Change;
        if (_turn > 0.5f)
            Air = AirOf(place, _next.Mood);
        if (_turn < 1f)
            return;
        _now = _next;
        _turn = 0f;
    }

    public void Put(Scene scene)
    {
        scene.Sky = Of(_now).Result;
        bool changes = _next != _now && Of(_next).IsCompletedSuccessfully;
        scene.Next = changes ? Of(_next).Result : null;
        scene.Turn = changes ? (int)(Math.Clamp(_turn, 0f, 1f) * 256f) : 0;
    }
}
