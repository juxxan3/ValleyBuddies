using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Legacy;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>
/// v13.2.0 The week of a family with a shop. On Mondays it is closed, because they need a day for themselves. On Thursdays the child has the
/// whole day for their own work, and the shop opens only if whoever shares their life can keep it. On the other days each one has a part.
/// </summary>
internal static class ShopWeek
{
    /// <summary>In minutes since midnight: when it opens with two people and with one, when the child comes, when they take the counter and when it closes.</summary>
    internal const int Opens = 540, OpensAlone = 780, ChildArrives = 710, TakesOver = 740, Closes = 1020;

    /// <summary>How many days they stay at home when a baby has just been born.</summary>
    private const int BabyDays = 14;

    /// <summary>
    /// While whoever shares their life is seen in the shop, the real one is inside it too, out of sight. So nobody is in two places.
    /// </summary>
    internal static readonly Vector2 Apart = new(-60f, -60f);

    private static readonly Dictionary<string, (int At, bool Today, bool Now)> Seen = new(StringComparer.Ordinal);

    internal static void Forget() => Seen.Clear();

    private static int Day => Game1.dayOfMonth % 7;

    internal static bool IsDayOff => Day == 1;
    internal static bool IsFieldDay => Day == 4;

    internal static bool IsFirstDay(GrownChildProfile child) => child.ShopOpenedOn > 0 && child.ShopOpenedOn == Game1.Date.TotalDays;

    // ------------------------------------------------------------------ who works today, and where
    /// <summary>Whether the child spends the afternoon in the shop.</summary>
    internal static bool ChildKeeps(GrownChildProfile child) =>
        !Utility.isFestivalDay() && child.PendingRobinErrandKind.Length == 0 && (IsFirstDay(child) || !IsDayOff && !IsFieldDay);

    /// <summary>Whether whoever shares their life has a job of their own in the valley.</summary>
    internal static bool WorksInTown(GrownChildProfile child) => child.IsMarried && ShopDutyDetector.HasValleyShopOrWorkDuty(child.PartnerNpcId);

    /// <summary>Whether they have to be there today.</summary>
    internal static bool GoesToTown(GrownChildProfile child)
    {
        if (!WorksInTown(child) || Day is 6 or 0 || !ShopDutyDetector.IsValleyShopOpenToday(child.PartnerNpcId) || GrownChildTerritoryHelper.ResolveTerritoryLocation(child) is not { } land)
            return false;
        return !Game1.IsRainingHere(land) && (Game1.season != Season.Winter || GrownChildTerritoryHelper.IsAllSeasonTerritory(land));
    }

    /// <summary>The days when they give their parents a hand on the farm. Whoever has a shop has more time for it on Thursdays.</summary>
    internal static bool HelpsParents(GrownChildProfile child) => Day is 2 or 5 or 0 || IsFieldDay && child.ShopOpenedOn > 0;

    internal static bool IsHomeWithBaby(GrownChildProfile child)
    {
        if (!child.IsMarried || Game1.GetPlayer(child.OwnerFarmerId, onlyOnline: false) is not { } parent)
            return false;
        int birth = GrownChildLegacyModule.DaysOf(parent, child).Birth;
        return birth > 0 && Game1.Date.TotalDays - birth is >= 0 and < BabyDays;
    }

    /// <summary>Whether whoever shares their life looks after the shop until the child comes, or the whole day if the child does not.</summary>
    internal static bool PartnerKeeps(GrownChildProfile child) =>
        child.IsMarried && !Utility.isFestivalDay() && !IsDayOff && !IsFirstDay(child) && !(IsFieldDay && WorksInTown(child)) && !IsHomeWithBaby(child);

    // ------------------------------------------------------------------ whether it is open
    internal static bool IsOpenToday(GrownChildProfile child) => ShopHouse.IsOpen(child) && (ChildKeeps(child) || PartnerKeeps(child));

    /// <summary>The same, and whether it is open at this moment. It is asked for every drawing, so the answer is kept until the clock changes.</summary>
    internal static (bool Today, bool Now) Of(GrownChildProfile child)
    {
        int at = Game1.Date.TotalDays * 10000 + Game1.timeOfDay;
        if (Seen.TryGetValue(child.ChildNpcId, out var seen) && seen.At == at)
            return (seen.Today, seen.Now);
        float now = SchoolHours.Minutes(Game1.timeOfDay);
        bool isToday = IsOpenToday(child), isNow = isToday && now >= (PartnerKeeps(child) ? Opens : IsFirstDay(child) ? 0 : OpensAlone) && now < Closes;
        Seen[child.ChildNpcId] = (at, isToday, isNow);
        return (isToday, isNow);
    }

    /// <summary>Whoever shares the life of the child, if they are working in the shop right now.</summary>
    internal static NPC? PartnerIn(GrownChildProfile child, GameLocation inside) =>
        child.IsMarried ? inside.characters.FirstOrDefault(each => each.Name == child.PartnerNpcId && each.Position.X < -640f) : null;

    /// <summary>What the sign beside the door says.</summary>
    internal static void ReadHours(GrownChildProfile child)
    {
        Dictionary<string, object> tokens = ShopTalk.Tokens(child, null);
        if (!ShopHouse.IsOpen(child))
        {
            Game1.drawObjectDialogue(I18n.Get("shop.child.closed", tokens));
            return;
        }
        var lines = new List<string> { I18n.Get("shop.child.sign." + (!child.IsMarried ? "alone" : WorksInTown(child) ? "job" : "team"), tokens) };
        if (!IsOpenToday(child))
            lines.Add(I18n.Get("shop.child.sign." + (IsDayOff ? "monday" : "thursday"), tokens));
        Game1.playSound("shwip");
        Game1.multipleDialogues(lines.ToArray());
    }
}
