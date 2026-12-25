using System;
using System.Collections.Generic;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.4.1 A child who lives far from the valley (a farm of another mod, several maps away) needs up to eight in-game hours to
/// reach the shops at the normal walking pace: it arrived after closing time, gathered nothing and was still on the road at
/// midnight. On long trips the child walks briskly through the maps where nobody is watching, and at the normal pace in front
/// of any player. Short trips around the valley keep their usual timing.
/// </summary>
public sealed partial class GrownChildHouseholdRoutineService
{
    private const int NormalWalkSpeed = 2;
    private const int BriskWalkSpeed = 4;
    private const int LongTripMinMaps = 4;

    private readonly HashSet<string> _walkingBriskly = new(StringComparer.OrdinalIgnoreCase);
    private Predicate<string>? _settleAfterLongTrip;

    private int ResolveJourneySpeed(string childId, ActiveMultiMapJourney journey, GameLocation loc)
    {
        if (journey.RouteLength < LongTripMinMaps || loc.farmers.Any())
            return NormalWalkSpeed;
        _walkingBriskly.Add(childId);
        return BriskWalkSpeed;
    }

    /// <summary>Back to the normal pace as soon as the trip ends, whatever ended it (arrival, recruitment, a new plan...).</summary>
    private void SettleFinishedLongTrips()
    {
        if (_walkingBriskly.Count == 0)
            return;
        _settleAfterLongTrip ??= childId =>
        {
            if (_activeJourneys.ContainsKey(childId))
                return false;
            RestoreNormalWalkSpeed(childId);
            return true;
        };
        _walkingBriskly.RemoveWhere(_settleAfterLongTrip);
    }

    /// <summary>Save-safety: a brisk pace is never written to the save file.</summary>
    public void OnDayEnding()
    {
        foreach (string childId in _walkingBriskly)
            RestoreNormalWalkSpeed(childId);
        _walkingBriskly.Clear();
        // The day is over: an unfinished trip must not raise the pace again between now and the save
        _activeJourneys.Clear();
    }

    private static void RestoreNormalWalkSpeed(string childId)
    {
        var npc = Game1.getCharacterFromName(childId, mustBeVillager: false);
        if (npc != null && npc.speed == BriskWalkSpeed)
            npc.speed = NormalWalkSpeed;
    }
}
