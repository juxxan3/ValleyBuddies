using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Internal;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.4.1 Second, honest source of building materials: while the valley has no real Wood / Stone left to gather (above all
/// Stone before the Quarry bridge is repaired, when vanilla Mountain and Backwoods hold no loose rocks at all), a grown child
/// walks to Robin's counter and buys what the next building needs with its OWN savings, at the live Carpenter shop price.
/// 0 invented materials, 0 parent money. Host-only mutations.
/// </summary>
public static class GrownChildRobinMaterialsService
{
    public const string ActivityTag = "buying_materials_robin";
    public static readonly Point CounterStand = new(8, 20);

    /// <summary>Pocket money a Rancher keeps while the first Coop (its own savings goal) is still being prepared.</summary>
    private const int PocketMoneyGold = 200;
    /// <summary>A trip must be worth the walk (or complete the missing amount).</summary>
    private const int MinUnitsPerTrip = 25;
    private const int MaxUnitsPerTrip = 200;
    /// <summary>Robin's first-year prices (10g wood, 20g stone) are fair; her later ones are not for an optional building.</summary>
    private const int MaxFairUnitPrice = 30;
    /// <summary>Largest share of the savings that may go into materials at Robin's later, higher prices.</summary>
    private const int DearMaterialsSavingsPercent = 40;
    /// <summary>Half of the wood and stone of a first Coop rounded down: below it the child may buy the rest.</summary>
    private const int MaxUnitsToFinishFirstCoop = 75;
    private const float CounterReach = 4.6f;

    private const string WoodQid = "(O)388";
    private const string StoneQid = "(O)390";

    private static readonly HashSet<string> _boughtToday = new(StringComparer.OrdinalIgnoreCase);
    private static int _priceDay = -1;
    private static int _woodPrice = -1;
    private static int _stonePrice = -1;

    public static void ClearDailyState()
    {
        _boughtToday.Clear();
        _priceDay = -1;
    }

    /// <summary>True when the child should walk to Robin now: shop open, not bought yet today, and a useful amount is affordable.</summary>
    public static bool ShouldVisitRobin(GrownChildProfile? profile, int timeOfDay, int woodToBuy, int stoneToBuy)
    {
        if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;
        if (!GrownChildEconomyService.IsEconomyEnabled() || _boughtToday.Contains(profile.ChildNpcId))
            return false;
        if (!GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow(timeOfDay))
            return false;
        PlanPurchase(profile, woodToBuy, stoneToBuy, out int wood, out int stone, out _);
        return wood + stone > 0;
    }

    /// <summary>Completes the purchase once the child is really standing at (or, when nobody watches, inside) Robin's shop.</summary>
    public static bool TryBuyAtCounter(GrownChildProfile? profile, NPC? npc, bool watched, int woodToBuy, int stoneToBuy, ulong gameTick)
    {
        if (!Context.IsMainPlayer || profile == null || npc?.currentLocation == null || _boughtToday.Contains(profile.ChildNpcId))
            return false;
        if (!string.Equals(npc.currentLocation.NameOrUniqueName, "ScienceHouse", StringComparison.OrdinalIgnoreCase)
            || !GrownChildHouseholdRoutineService.IsRobinOpenNow())
            return false;
        if (watched && Vector2.Distance(npc.Tile, CounterStand.ToVector2()) > CounterReach)
            return false;

        PlanPurchase(profile, woodToBuy, stoneToBuy, out int wood, out int stone, out _);
        int woodAdded = wood > 0 ? profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood) : 0;
        int stoneAdded = stone > 0 ? profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone) : 0;
        int cost = woodAdded * Math.Max(0, _woodPrice) + stoneAdded * Math.Max(0, _stonePrice);
        _boughtToday.Add(profile.ChildNpcId);
        if (cost <= 0)
            return false;

        profile.SavingsGold = Math.Max(0, profile.SavingsGold - cost);
        string bought = LedgerWords.Things(new Dictionary<string, int> { ["(O)388"] = woodAdded, ["(O)390"] = stoneAdded });
        GrownChildEconomyService.Instance.RecordLedgerTransaction(profile, -cost, "buy_materials", bought, notifyParentIfSale: false);
        GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

        if (watched)
        {
            var loc = npc.currentLocation;
            npc.faceDirection(0);
            if (Game1.currentLocation == loc)
                loc.playSound("purchase", npc.Tile);
            if (BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            {
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, I18n.Get("grown_child.gather.bubble.robin_materials", new { materials = bought }), 3600);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600, isPrioritySpeech: false);
            }
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Gathering] '{profile.DisplayName}' bought {woodAdded} wood and {stoneAdded} stone from Robin for {cost}g (savings {profile.SavingsGold}g).",
            LogLevel.Trace);
        return true;
    }

    private static void PlanPurchase(GrownChildProfile profile, int woodToBuy, int stoneToBuy, out int wood, out int stone, out int cost)
    {
        RefreshPrices();
        int budget = profile.SavingsGold - GrownChildEconomyService.GetCommittedConstructionGold(profile) - ResolveReserve(profile);
        stone = IsWorthBuying(profile, stoneToBuy, _stonePrice) ? AffordableUnits(stoneToBuy, _stonePrice, budget) : 0;
        cost = stone * Math.Max(0, _stonePrice);
        wood = IsWorthBuying(profile, woodToBuy, _woodPrice) ? AffordableUnits(woodToBuy, _woodPrice, budget - cost) : 0;
        cost += wood * Math.Max(0, _woodPrice);
    }

    private static int AffordableUnits(int missing, int price, int budget)
    {
        if (missing <= 0 || price <= 0 || budget < price)
            return 0;
        int units = Math.Min(Math.Min(missing, MaxUnitsPerTrip), budget / price);
        return units >= Math.Min(missing, MinUnitsPerTrip) ? units : 0;
    }

    /// <summary>
    /// From the second year on Robin charges several times more. That is worth it for the 50 stones of a first Coop (the child
    /// has no trade without it) and for a child so well off that everything still missing is a small part of the savings;
    /// never for emptying the purse on an optional building.
    /// </summary>
    private static bool IsWorthBuying(GrownChildProfile profile, int units, int unitPrice)
    {
        if (units <= 0 || unitPrice <= 0)
            return false;
        return unitPrice <= MaxFairUnitPrice
            || NeedsMaterialsForFirstCoop(profile)
            || (long)units * unitPrice <= profile.SavingsGold / 100L * DearMaterialsSavingsPercent;
    }

    private static bool NeedsMaterialsForFirstCoop(GrownChildProfile profile)
        => GrownChildRanchService.IsPreparingFirstCoop(profile);

    /// <summary>
    /// A Rancher who already gathered at least half of the first Coop by hand, and whose savings can take it once the Coop itself
    /// is set aside, buys the last pieces from Robin instead of waiting many days for a handful of wood.
    /// </summary>
    internal static bool ShouldFinishFirstCoopAtRobin(GrownChildProfile profile, int missingWood, int missingStone)
    {
        int units = Math.Max(0, missingWood) + Math.Max(0, missingStone);
        if (units <= 0 || units > MaxUnitsToFinishFirstCoop || !NeedsMaterialsForFirstCoop(profile))
            return false;
        RefreshPrices();
        if ((missingWood > 0 && _woodPrice <= 0) || (missingStone > 0 && _stonePrice <= 0))
            return false;
        long cost = (long)Math.Max(0, missingWood) * Math.Max(0, _woodPrice) + (long)Math.Max(0, missingStone) * Math.Max(0, _stonePrice);
        return cost * 100L <= (long)(profile.SavingsGold - GrownChildRanchService.CoopCostGold) * DearMaterialsSavingsPercent;
    }

    /// <summary>True when this child can justify buying that much stone from Robin at today's price.</summary>
    public static bool IsStoneWorthBuying(GrownChildProfile profile, int units)
    {
        RefreshPrices();
        return IsWorthBuying(profile, units, _stonePrice);
    }

    /// <summary>
    /// What a Rancher without a Coop still has to pay Robin for materials the valley cannot provide: part of the first-Coop
    /// goal, so the savings for it are not spent on furniture while the child keeps asking for stones.
    /// </summary>
    public static int EstimateFirstCoopMaterialsGold(GrownChildProfile profile)
    {
        if (!NeedsMaterialsForFirstCoop(profile))
            return 0;
        GrownChildRanchService.GetRanchBuildCostsAndShortfall(profile, "Coop",
            out _, out _, out _, out _, out int missingWood, out int missingStone);
        GrownChildResourceGatheringService.GetAmountsWithoutRealSource(missingWood, missingStone, out int woodToBuy, out int stoneToBuy);
        RefreshPrices();
        return woodToBuy * Math.Max(0, _woodPrice) + stoneToBuy * Math.Max(0, _stonePrice);
    }

    private static int ResolveReserve(GrownChildProfile profile)
    {
        // The Rancher's operating reserve IS the first Coop, and the Coop cannot start without these very materials
        if (NeedsMaterialsForFirstCoop(profile))
            return PocketMoneyGold;
        return Math.Max(PocketMoneyGold, GrownChildHomeDecorService.GetOperatingReserveGold(profile));
    }

    private static void RefreshPrices()
    {
        int today = Game1.Date.TotalDays;
        if (_priceDay == today)
            return;
        _priceDay = today;
        _woodPrice = -1;
        _stonePrice = -1;
        try
        {
            foreach (var kv in ShopBuilder.GetShopStock("Carpenter"))
            {
                // Only plain gold offers (a trade item or a multi-unit stack is not a per-unit price)
                if (kv.Key is not Item item || kv.Value == null || kv.Value.Price <= 0 || kv.Value.TradeItem != null || item.Stack > 1)
                    continue;
                if (item.QualifiedItemId == WoodQid)
                    _woodPrice = kv.Value.Price;
                else if (item.QualifiedItemId == StoneQid)
                    _stonePrice = kv.Value.Price;
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Carpenter stock could not be read today: {ex.Message}", LogLevel.Trace);
        }
    }
}
