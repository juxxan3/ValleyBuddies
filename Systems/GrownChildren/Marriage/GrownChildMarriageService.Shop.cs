using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v13.2.0 What whoever is married to a grown child does for their shop: they keep it in the morning, they lend a hand in the afternoon, they
/// look for things to sell, and on the day off the two of them go for a walk. While they work in the shop the real one is inside it, out of
/// sight, and every screen draws them there, so nobody is ever seen in two places.
/// </summary>
public sealed partial class GrownChildMarriageService
{
    /// <summary>In minutes: how early they set off, how late they can still come, and the rest between keeping the shop and coming back to it.</summary>
    private const int ShopSetsOff = 15, ShopStillComes = 90, ShopRests = 45;
    private const int WalkFrom = 720, WalkUntil = 1140, BackFromTown = 930;

    private readonly Dictionary<string, int> _shopMorningOver = new(StringComparer.OrdinalIgnoreCase), _shopChildSince = new(StringComparer.OrdinalIgnoreCase), _shopVisitEnds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _shopVisitOver = new(StringComparer.OrdinalIgnoreCase), _walkNow = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Map, Point Tile)> _walkLast = new(StringComparer.OrdinalIgnoreCase), _walkEntry = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _searchNextTick = new(StringComparer.OrdinalIgnoreCase);

    private void ForgetShopDay()
    {
        _shopMorningOver.Clear();
        _shopChildSince.Clear();
        _shopVisitEnds.Clear();
        _shopVisitOver.Clear();
        _walkNow.Clear();
        _walkLast.Clear();
        _walkEntry.Clear();
        _searchNextTick.Clear();
    }

    private void ForgetShopDay(string id)
    {
        _shopMorningOver.Remove(id);
        _shopChildSince.Remove(id);
        _shopVisitEnds.Remove(id);
        _shopVisitOver.Remove(id);
        _walkNow.Remove(id);
        _walkLast.Remove(id);
        _walkEntry.Remove(id);
        _searchNextTick.Remove(id);
    }

    /// <summary>Returns true while the shop, the search or the walk decide what they do. Otherwise their usual day goes on.</summary>
    private bool TickPartnerShop(GameLocation cottageLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        if (ShopHouse.Standing(profile) is not { } shop)
            return false;
        bool isIn = ReferenceEquals(partner.currentLocation, shop.Inside);
        int now = (int)SchoolHours.Minutes(Game1.timeOfDay);
        if (!FamilyLife.IsOn || !IsWantedInShop(profile, childNpc, shop.Inside, now, out Visit? visit))
        {
            if (!isIn)
                return FamilyLife.IsOn && (TickPartnerSearch(partner, profile, now, gameTick) || TickPartnerWalk(childNpc, partner, profile, now, gameTick));
            Point step = ShopHouse.Step(shop.House);
            PlayPartnerHouseholdSound(shop.Place, "doorClose", step.ToVector2());
            Game1.warpCharacter(partner, shop.Place.NameOrUniqueName, step.ToVector2());
            LockPartnerToChildHousehold(partner);
            partner.faceDirection(2);
            return true;
        }
        if (!isIn)
            return TickPartnerWayToShop(shop, cottageLoc, childNpc, partner, profile, visit, now, gameTick);
        if (partner.Position.X >= -640f)
        {
            partner.controller = null;
            partner.Position = ShopWeek.Apart * 64f;
        }
        return true;
    }

    /// <summary>Whether they should be in the shop: in the morning until the child takes the counter, and once in the afternoon.</summary>
    private bool IsWantedInShop(GrownChildProfile profile, NPC childNpc, GameLocation inside, int now, out Visit? visit)
    {
        visit = null;
        string id = profile.ChildNpcId;
        if (!ShopWeek.IsOpenToday(profile) || ShopWeek.IsHomeWithBaby(profile))
            return false;
        bool isChildIn = ReferenceEquals(childNpc.currentLocation, inside);
        if (ShopWeek.PartnerKeeps(profile) && !_shopMorningOver.ContainsKey(id))
        {
            if (isChildIn && now >= ShopWeek.TakesOver && !_shopChildSince.ContainsKey(id))
                _shopChildSince[id] = now;
            bool isOver = now >= ShopWeek.Closes || now >= ShopWeek.ChildArrives && ShopWeek.GoesToTown(profile) || isChildIn && _shopChildSince.TryGetValue(id, out int since) && now >= since + 10;
            if (!isOver)
                return now >= ShopWeek.Opens - 10;
            _shopMorningOver[id] = now;
        }
        if (_shopVisitOver.Contains(id) || ShopBook.Of(profile) is not { } book || book.Day != Game1.Date.TotalDays || book.Visits.Find(static each => each.IsPartner) is not { } plan)
            return false;
        if (_shopVisitEnds.TryGetValue(id, out int ends))
        {
            if (now < ends)
                return true;
            _shopVisitOver.Add(id);
            return false;
        }
        int at = Math.Max(plan.At, _shopMorningOver.TryGetValue(id, out int over) ? over + ShopRests : 0);
        if (now > at + ShopStillComes || now >= ShopWeek.Closes - 20)
        {
            _shopVisitOver.Add(id);
            return false;
        }
        visit = plan with { At = at };
        return isChildIn && now >= at - ShopSetsOff;
    }

    /// <summary>If anybody can see them they go on foot and open the door like everybody else.</summary>
    private bool TickPartnerWayToShop((Building House, GameLocation Place, GameLocation Inside) shop, GameLocation cottageLoc, NPC childNpc, NPC partner, GrownChildProfile profile, Visit? visit, int now, ulong gameTick)
    {
        string id = profile.ChildNpcId, key = "shopin:" + id;
        GameLocation? from = partner.currentLocation;
        bool isSeen = GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(from), isAtHome = ReferenceEquals(from, cottageLoc);
        if (isAtHome && (isSeen || GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(shop.Place)))
        {
            // out through their own door first
            if (TryBringPartnerOutToTerritory(shop.Place, cottageLoc, childNpc, partner, profile, out _) || isSeen || !TrackIndoorPartnerStuckOrTimeout("shopout:" + id, partner, gameTick, maxStuckTicks: 600, maxTotalTicks: 1800UL))
                return true;
        }
        else if (isSeen)
        {
            if (!ReferenceEquals(from, shop.Place))
                return false;           // somebody is with them somewhere else: they come as soon as nobody is looking
            Point step = ShopHouse.Step(shop.House);
            if (Vector2.Distance(partner.Tile, step.ToVector2()) > 1.25f)
            {
                if (!_partnerIndoorTaskStartedTick.ContainsKey(key))
                {
                    GrownChildTerritoryWorkDirector.Instance.ClearPartnerZoneStateForChild(id, resetDailyCount: false);
                    LockPartnerToChildHousehold(partner);
                }
                if (!TrackIndoorPartnerStuckOrTimeout(key, partner, gameTick, maxStuckTicks: 150, maxTotalTicks: 1800UL) && (partner.controller != null || TryStartAStarWalk(shop.Place, partner, step)))
                    return true;
                if (shop.Place.farmers.Any(each => Vector2.Distance(each.Tile, partner.Tile) < 16f))
                {
                    ResetIndoorPartnerTaskTimer(key);
                    return true;        // there is no way to the door right now, and somebody is looking
                }
            }
            PlayPartnerHouseholdSound(shop.Place, "doorClose", step.ToVector2());
        }
        else if (visit != null && now < visit.At)
        {
            return false;               // nobody sees them walk, so they come at their time
        }
        ResetIndoorPartnerTaskTimer(key);
        ResetIndoorPartnerTaskTimer("shopout:" + id);
        GrownChildTerritoryWorkDirector.Instance.ClearPartnerZoneStateForChild(id, resetDailyCount: false);
        LockPartnerToChildHousehold(partner);
        partner.Halt();
        Game1.warpCharacter(partner, shop.Inside.NameOrUniqueName, ShopWeek.Apart);
        if (visit != null)
            _shopVisitEnds[id] = ShopBook.PartnerCame(profile, shop);
        return true;
    }

    /// <summary>On the days when they bring something they have found, they can be met where they look for it.</summary>
    private bool TickPartnerSearch(NPC partner, GrownChildProfile profile, int now, ulong gameTick)
    {
        string id = profile.ChildNpcId;
        if (!_shopMorningOver.ContainsKey(id) || _shopVisitOver.Contains(id) || now >= ShopWeek.Closes || ShopWeek.GoesToTown(profile) || !ShopWeek.IsOpenToday(profile)
            || ShopBook.Of(profile) is not { Found: { } found, Came: < 0 } book || book.Day != Game1.Date.TotalDays || Game1.getLocationFromName(ShopFind.MapOf(found.Where)) is not { } place)
            return false;
        bool isThere = ReferenceEquals(partner.currentLocation, place);
        if (!isThere && !GrownChildTerritoryHelper.IsWarpUnobserved(partner.currentLocation, place))
            return false;
        if (isThere)
        {
            if (ReferenceEquals(Game1.currentLocation, place) && Vector2.Distance(Game1.player.Tile, partner.Tile) < 7f && ShopFolk.Do("search" + id))
                ModEntry.ConversationBridge.ShowCompanionBubble(partner, I18n.Get("shop.child.find.look"), 3800);
            if (partner.controller != null || _searchNextTick.TryGetValue(id, out ulong next) && gameTick < next)
                return true;
        }
        Point[] spots = ShopFind.SpotsOf(found.Where);
        Point goal = spots[(int)(gameTick / 540UL % (ulong)spots.Length)], spot = FindViewportFreeStandTile(place, goal, goal, partner, maxRadius: 4);
        _searchNextTick[id] = gameTick + 480UL;
        if (spot == Point.Zero)
            return isThere;
        if (isThere)
        {
            TryStartAStarWalk(place, partner, spot);
            return true;
        }
        GrownChildTerritoryWorkDirector.Instance.ClearPartnerZoneStateForChild(id, resetDailyCount: false);
        LockPartnerToChildHousehold(partner);
        partner.Halt();
        Game1.warpCharacter(partner, place.NameOrUniqueName, spot.ToVector2());
        return true;
    }

    /// <summary>On Mondays the shop is closed, and in the afternoon the two of them go for a walk through the valley.</summary>
    private bool TickPartnerWalk(NPC childNpc, NPC partner, GrownChildProfile profile, int now, ulong gameTick)
    {
        string id = profile.ChildNpcId;
        if (!ShopWeek.IsDayOff || now is < WalkFrom or >= WalkUntil || childNpc.currentLocation is not { } there || partner.currentLocation is not { } here || !ShopHouse.IsOpen(profile) || ShopWeek.IsHomeWithBaby(profile)
            || ShopWeek.GoesToTown(profile) && now < BackFromTown || GrownChildControlArbiter.GetActiveOwner(id) == ChildControlOwner.CompanionOrJob)
        {
            _walkNow.Remove(id);
            return false;
        }
        string map = there.NameOrUniqueName;
        if (!_walkEntry.TryGetValue(id, out var entry) || entry.Map != map)
            _walkEntry[id] = entry = (map, childNpc.TilePoint);
        bool isWith = _walkNow.Contains(id), isTogether = ReferenceEquals(here, there);
        bool isOut = there.IsOutdoors && !string.Equals(map, GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(map, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);
        if (!isOut && (!isWith || isTogether || !there.IsOutdoors))
        {
            _walkNow.Remove(id);
            return false;               // at home everything goes on as on any other day
        }
        if (isTogether)
        {
            _walkNow.Add(id);
            _walkLast[id] = (map, childNpc.TilePoint);
            WalkBeside(there, childNpc, partner, profile, gameTick);
            return true;
        }
        bool isSeenHere = GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(here), isSeenThere = GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(there);
        if (!isWith && (isSeenHere || isSeenThere))
            return false;               // they join the child when nobody is looking
        if (isWith && isSeenHere && _walkLast.TryGetValue(id, out var last) && last.Map == here.NameOrUniqueName)
        {
            // they leave this map by the same place as the child
            string key = "walk:" + id;
            if (Vector2.Distance(partner.Tile, last.Tile.ToVector2()) > 1.6f && !TrackIndoorPartnerStuckOrTimeout(key, partner, gameTick, maxStuckTicks: 150, maxTotalTicks: 900UL)
                && (partner.controller != null || TryStartAStarWalk(here, partner, last.Tile)))
                return true;
            ResetIndoorPartnerTaskTimer(key);
        }
        Point goal = isSeenThere ? entry.Tile : childNpc.TilePoint, stand = FindViewportFreeStandTile(there, goal, goal, partner, maxRadius: 3);
        if (stand == Point.Zero)
            return isWith;
        GrownChildTerritoryWorkDirector.Instance.ClearPartnerZoneStateForChild(id, resetDailyCount: false);
        LockPartnerToChildHousehold(partner);
        partner.Halt();
        Game1.warpCharacter(partner, map, stand.ToVector2());
        _walkNow.Add(id);
        return true;
    }

    private void WalkBeside(GameLocation place, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        string id = profile.ChildNpcId;
        if (Vector2.Distance(partner.Tile, childNpc.Tile) <= 2.2f)
        {
            if (partner.controller == null && childNpc.controller == null)
                TickPartnerFollowChild(place, childNpc, partner, profile, gameTick);
        }
        else if (partner.controller == null || !_partnerFollowChildAnchor.TryGetValue(id, out Point plan) || Vector2.Distance(plan.ToVector2(), childNpc.Tile) > 2f)
        {
            Point beside = NpcActionExecutor.GetAdjacentWalkableTile(place, childNpc.TilePoint, partner.TilePoint, partner);
            if (beside != Point.Zero && beside != partner.TilePoint && TryStartAStarWalk(place, partner, beside))
                _partnerFollowChildAnchor[id] = childNpc.TilePoint;
        }
        if (Vector2.Distance(partner.Tile, childNpc.Tile) < 5f && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(place) && _triggeredVisitBanterToday.Add(id))
            AmbientTownBanterService.Instance.TryTriggerCourtshipOrMarriedBanter(profile, childNpc, partner, isMarried: true, gameTick);
    }
}
