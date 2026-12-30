using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildRanchService
{
    /// <summary>
    /// Returns a NEW list of the child's animals (safe to keep / enumerate while mutating the world).
    /// Thin wrapper over <see cref="FillOwnedAnimals"/> so every existing caller keeps its behavior.
    /// </summary>
    public static List<(FarmAnimal Animal, GameLocation Location)> GetOwnedAnimals(GrownChildProfile? profile)
    {
        var result = new List<(FarmAnimal Animal, GameLocation Location)>();
        FillOwnedAnimals(profile, result);
        return result;
    }

    /// <summary>
    /// v9.0 Allocation-free variant: clears and fills <paramref name="buffer"/> with the child's animals on the
    /// territory map and inside the owned Coop / Barn. Dedupes by <c>myID</c> with a linear scan of the buffer
    /// (at most ~10 animals per child), no HashSet and no temporary arrays.
    /// </summary>
    internal static void FillOwnedAnimals(GrownChildProfile? profile, List<(FarmAnimal Animal, GameLocation Location)> buffer)
    {
        if (buffer == null)
            return;
        buffer.Clear();
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return;

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false);
        TryResolveOwnedRanchBuilding(profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: false);

        void AppendOutdoorAnimals(GameLocation? loc)
        {
            if (loc?.animals == null)
                return;
            foreach (var a in loc.animals.Values)
            {
                if (IsOwnedChildAnimal(a, profile.ChildNpcId) && !BufferContainsAnimal(buffer, a.myID.Value))
                    buffer.Add((a, loc));
            }
        }

        AppendOutdoorAnimals(farm);
        if (coopLoc != null && !ReferenceEquals(coopLoc, farm))
            AppendOutdoorAnimals(coopLoc);
        if (barnLoc != null && !ReferenceEquals(barnLoc, farm) && !ReferenceEquals(barnLoc, coopLoc))
            AppendOutdoorAnimals(barnLoc);

        AppendOwnedAnimalsInHouse(coop, profile.ChildNpcId, buffer);
        AppendOwnedAnimalsInHouse(barn, profile.ChildNpcId, buffer);
    }

    private static void AppendOwnedAnimalsInHouse(Building? building, string childNpcId, List<(FarmAnimal Animal, GameLocation Location)> buffer)
    {
        if (building?.GetIndoors() is not AnimalHouse ah)
            return;
        foreach (var a in ah.animals.Values)
        {
            if (IsOwnedChildAnimal(a, childNpcId) && !BufferContainsAnimal(buffer, a.myID.Value))
                buffer.Add((a, ah));
        }
    }

    private static bool BufferContainsAnimal(List<(FarmAnimal Animal, GameLocation Location)> buffer, long animalId)
    {
        for (int i = 0; i < buffer.Count; i++)
        {
            if (buffer[i].Animal != null && buffer[i].Animal.myID.Value == animalId)
                return true;
        }
        return false;
    }

    // Reusable scratch buffer for the frequent read-only checks below (game thread only, never handed out)
    private static readonly List<(FarmAnimal Animal, GameLocation Location)> s_ownedAnimalsScratch = new(16);

    /// <summary>Allocation-free count of the child's owned animals (frequent eligibility / lock checks).</summary>
    internal static int CountOwnedAnimals(GrownChildProfile? profile)
    {
        FillOwnedAnimals(profile, s_ownedAnimalsScratch);
        int count = s_ownedAnimalsScratch.Count;
        s_ownedAnimalsScratch.Clear();
        return count;
    }

    private static int CountOwnedAnimalsMatching(AnimalHouse ah, string childNpcId, Func<string, bool> typePredicate, GameLocation? buildingLoc = null)
    {
        int count = 0;
        var parentLoc = buildingLoc ?? ah.GetParentLocation() ?? Game1.getFarm();
        foreach (long aid in ah.animalsThatLiveHere)
        {
            FarmAnimal? found = null;
            if (ah.animals.TryGetValue(aid, out var inAh)) found = inAh;
            else if (parentLoc != null && parentLoc.animals.TryGetValue(aid, out var onFarm)) found = onFarm;
            if (found != null && IsOwnedChildAnimal(found, childNpcId) && typePredicate(found.type.Value ?? string.Empty))
                count++;
        }
        return count;
    }

    /// <summary>Global cap of child-owned animals across all of a child's buildings (60 FPS protection).</summary>
    public const int MaxOwnedAnimalsPerChild = 10;

    /// <summary>Savings that must remain AFTER any non-starter animal purchase (seeds and next estate build keep flowing).</summary>
    public const int NonStarterAnimalOperatingReserveGold = 1200;

    /// <summary>Act 3 progressive investment: at most this many extra animals per Marnie visit (one visit per day).</summary>
    public const int MaxExpansionExtraAnimalsPerVisit = 2;

    /// <summary>
    /// Per-building cap for child-owned animals: Coop/Barn 4, Big 6, Deluxe 8, always bounded by the
    /// building's real vanilla <c>animalLimit</c>.
    /// </summary>
    public static int GetChildAnimalCapForHouse(AnimalHouse? ah, int tier)
    {
        if (ah == null)
            return 0;
        int tierCap = tier >= 3 ? 8 : (tier == 2 ? 6 : 4);
        int vanillaLimit = ah.animalLimit.Value > 0 ? ah.animalLimit.Value : tierCap;
        return Math.Max(0, Math.Min(tierCap, vanillaLimit));
    }

    /// <summary>
    /// Allocation-free total of child-owned animals living in the child's finished Coop and Barn
    /// (counts animals both indoors and grazing outdoors through <c>animalsThatLiveHere</c>).
    /// </summary>
    public static int CountAllOwnedAnimalsNoAlloc(GrownChildProfile? profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return 0;

        int total = 0;
        TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false);
        if (coop?.GetIndoors() is AnimalHouse coopAh)
            total += CountOwnedAnimalsInHouse(coopAh, profile.ChildNpcId, coopLoc);
        TryResolveOwnedRanchBuilding(profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: false);
        if (barn?.GetIndoors() is AnimalHouse barnAh && !ReferenceEquals(barn, coop))
            total += CountOwnedAnimalsInHouse(barnAh, profile.ChildNpcId, barnLoc);
        return total;
    }

    /// <summary>
    /// Real savings required to buy one animal: starters cost exactly their vanilla price; any later animal
    /// must leave <see cref="NonStarterAnimalOperatingReserveGold"/> untouched after paying.
    /// </summary>
    /// <summary>v9.1.1 (Q10) Days Marnie re-purchases stay paused after the player sold the child's animals.</summary>
    private const int PlayerSoldAnimalsRebuyPauseDays = 28;

    /// <summary>
    /// v9.1.1 (Q10) Host: detects child-owned animals that vanished from the world outside a mod liquidation
    /// (sold by the player at the animal menu) and pauses Marnie re-purchases, closing the "sell the child's cows,
    /// let the child buy new ones with their savings" loop. Also seeds tracking for older saves.
    /// </summary>
    internal static bool ReconcilePlayerSoldAnimals(GrownChildProfile? profile)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;

        profile.TrackedOwnedAnimalIds ??= new List<long>();
        bool changed = false;
        int vanished = 0;

        if (profile.TrackedOwnedAnimalIds.Count > 0)
        {
            var stillOwned = new HashSet<long>();
            Utility.ForEachLocation(loc =>
            {
                if (loc?.animals == null || loc.animals.Length == 0)
                    return true;
                foreach (var a in loc.animals.Values)
                {
                    if (IsOwnedChildAnimal(a, profile.ChildNpcId))
                        stillOwned.Add(a.myID.Value);
                }
                return true;
            }, includeInteriors: true, includeGenerated: false);

            for (int i = profile.TrackedOwnedAnimalIds.Count - 1; i >= 0; i--)
            {
                if (!stillOwned.Contains(profile.TrackedOwnedAnimalIds[i]))
                {
                    profile.TrackedOwnedAnimalIds.RemoveAt(i);
                    vanished++;
                    changed = true;
                }
            }
        }

        FillOwnedAnimals(profile, s_ownedAnimalsScratch);
        for (int i = 0; i < s_ownedAnimalsScratch.Count; i++)
        {
            long id = s_ownedAnimalsScratch[i].Animal.myID.Value;
            if (!profile.TrackedOwnedAnimalIds.Contains(id))
            {
                profile.TrackedOwnedAnimalIds.Add(id);
                changed = true;
            }
        }
        s_ownedAnimalsScratch.Clear();

        if (vanished > 0)
        {
            profile.AnimalRebuyPauseUntilTotalDay = Game1.Date.TotalDays + PlayerSoldAnimalsRebuyPauseDays;
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Ranch] '{profile.DisplayName}': {vanished} owned animal(s) left the world outside a liquidation (sold by the player); Marnie re-purchases paused for {PlayerSoldAnimalsRebuyPauseDays} days.",
                LogLevel.Info);
        }

        if (changed)
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        return vanished > 0;
    }

    internal static bool IsAnimalRebuyPausedByPlayerSale(GrownChildProfile? profile)
        => profile != null && profile.AnimalRebuyPauseUntilTotalDay > 0 && Game1.Date.TotalDays < profile.AnimalRebuyPauseUntilTotalDay;

    public static int GetRequiredSavingsForMarnieAnimal(int unitCostGold, bool isStarterTier)
    {
        return isStarterTier
            ? Math.Max(0, unitCostGold)
            : Math.Max(0, unitCostGold) + NonStarterAnimalOperatingReserveGold;
    }

    public static bool TryGetNextNeededMarnieAnimal(
        GrownChildProfile? profile,
        out string buildingKind,
        out string animalType,
        out int unitCostGold,
        out bool isStarterTier)
    {
        return TryGetNextNeededMarnieAnimal(profile, out buildingKind, out animalType, out unitCostGold, out isStarterTier, out _);
    }

    /// <summary>
    /// Evaluates the next linear animal purchase goal across the child's finished Coop/Barn
    /// (regardless of current savings), for ANY career with its own animal building
    /// (Rancher, or Farmer/Fisher with an Act 3 Expansion Coop) while <c>CanPerformRanching</c> holds:
    /// 1. Coop Tier 1+: 2 Chickens (800g each)
    /// 2. Barn Tier 1+: 2 Cows (1,500g each)
    /// 3. Big/Deluxe Coop: 2 Ducks (1,200g each)
    /// 4. Big/Deluxe Barn: 2 Goats (4,000g each)
    /// 5. Deluxe Coop: 2 Rabbits (8,000g each)
    /// 6. Deluxe Barn: 1 Sheep (8,000g) and 1 Pig (16,000g)
    /// 7. Act 3 only: progressive extra animals up to the per-building cap (4/6/8).
    /// Every non-starter step respects the per-building cap and the global cap of 10 owned animals.
    /// </summary>
    public static bool TryGetNextNeededMarnieAnimal(
        GrownChildProfile? profile,
        out string buildingKind,
        out string animalType,
        out int unitCostGold,
        out bool isStarterTier,
        out bool isExpansionExtra)
    {
        buildingKind = string.Empty;
        animalType = string.Empty;
        unitCostGold = 0;
        isStarterTier = false;
        isExpansionExtra = false;

        if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformRanching(profile))
            return false;
        if (IsAnimalRebuyPausedByPlayerSale(profile))
            return false;

        // Strict territory-aware physical check: on buildable territories only buys animals for physical Coop/Barn
        // standing on the child's CURRENT territory; on non-buildable territories only if a real physical Coop/Barn
        // with free space exists elsewhere (e.g. Farm). Never buys into missing, unbuilt, or full buildings!
        TryResolveOwnedRanchBuildingForMarnie(profile, "Coop", out var coopLoc, out var coop);
        AnimalHouse? coopAh = coop != null && coop.daysOfConstructionLeft.Value <= 0 ? coop.GetIndoors() as AnimalHouse : null;
        int coopTier = coop != null ? GetBuildingTier(coop, isBarn: false) : 0;

        TryResolveOwnedRanchBuildingForMarnie(profile, "Barn", out var barnLoc, out var barn);
        AnimalHouse? barnAh = barn != null && barn.daysOfConstructionLeft.Value <= 0 ? barn.GetIndoors() as AnimalHouse : null;
        int barnTier = barn != null ? GetBuildingTier(barn, isBarn: true) : 0;

        if (coopAh == null && barnAh == null)
            return false;

        int coopOwned = coopAh != null ? CountOwnedAnimalsInHouse(coopAh, profile.ChildNpcId, coopLoc) : 0;
        int barnOwned = barnAh != null ? CountOwnedAnimalsInHouse(barnAh, profile.ChildNpcId, barnLoc) : 0;
        int totalOwnedAllBuildings = CountAllOwnedAnimalsNoAlloc(profile);
        int coopCap = GetChildAnimalCapForHouse(coopAh, coopTier);
        int barnCap = GetChildAnimalCapForHouse(barnAh, barnTier);
        bool globalRoom = totalOwnedAllBuildings < MaxOwnedAnimalsPerChild;
        bool coopHasRoom = coopAh != null && !coopAh.isFull() && coopOwned < coopCap && globalRoom;
        bool barnHasRoom = barnAh != null && !barnAh.isFull() && barnOwned < barnCap && globalRoom;

        // Priority 1: Starter Chickens in finished Coop (goal: 2 @ 800g each)
        if (coopAh != null && !coopAh.isFull() && globalRoom)
        {
            int chickens = CountOwnedAnimalsMatching(coopAh, profile.ChildNpcId, t => t.Contains("Chicken", StringComparison.OrdinalIgnoreCase), coopLoc);
            if (chickens < 2)
            {
                buildingKind = "Coop";
                animalType = chickens == 0 ? "White Chicken" : "Brown Chicken";
                unitCostGold = ChickenCostGold;
                isStarterTier = true;
                return true;
            }
        }

        // Priority 2: Starter Cows in finished Barn (goal: 2 @ 1,500g each)
        if (barnAh != null && !barnAh.isFull() && globalRoom)
        {
            int cows = CountOwnedAnimalsMatching(barnAh, profile.ChildNpcId, t => t.Contains("Cow", StringComparison.OrdinalIgnoreCase), barnLoc);
            if (cows < 2)
            {
                buildingKind = "Barn";
                animalType = cows == 0 ? "White Cow" : "Brown Cow";
                unitCostGold = CowCostGold;
                isStarterTier = true;
                return true;
            }
        }

        // Priority 2B (v9.4.1, Rancher by trade): fill the first Coop up to its cap with hens, one at a time and only while
        // a working cushion remains. Two hens paid so little that the Barn and the Big Cottage stayed out of reach.
        if (profile.IsRancher && !profile.IsLiquidatedRancher && coopHasRoom && coopTier < 2)
        {
            buildingKind = "Coop";
            animalType = coopOwned % 2 == 0 ? "White Chicken" : "Brown Chicken";
            unitCostGold = ChickenCostGold;
            isStarterTier = false;
            return true;
        }

        // Priority 3: Tier 2 Big Coop -> 2 Ducks (1,200g each)
        if (coopHasRoom && coopTier >= 2)
        {
            int ducks = CountOwnedAnimalsMatching(coopAh!, profile.ChildNpcId, t => string.Equals(t, "Duck", StringComparison.OrdinalIgnoreCase), coopLoc);
            if (ducks < 2)
            {
                buildingKind = "Coop";
                animalType = "Duck";
                unitCostGold = DuckCostGold;
                isStarterTier = false;
                return true;
            }
        }

        // Priority 4: Tier 2 Big Barn -> 2 Goats (4,000g each)
        if (barnHasRoom && barnTier >= 2)
        {
            int goats = CountOwnedAnimalsMatching(barnAh!, profile.ChildNpcId, t => string.Equals(t, "Goat", StringComparison.OrdinalIgnoreCase), barnLoc);
            if (goats < 2)
            {
                buildingKind = "Barn";
                animalType = "Goat";
                unitCostGold = GoatCostGold;
                isStarterTier = false;
                return true;
            }
        }

        // Priority 5: Tier 3 Deluxe Coop -> 2 Rabbits (8,000g each)
        if (coopHasRoom && coopTier >= 3)
        {
            int rabbits = CountOwnedAnimalsMatching(coopAh!, profile.ChildNpcId, t => string.Equals(t, "Rabbit", StringComparison.OrdinalIgnoreCase), coopLoc);
            if (rabbits < 2)
            {
                buildingKind = "Coop";
                animalType = "Rabbit";
                unitCostGold = RabbitCostGold;
                isStarterTier = false;
                return true;
            }
        }

        // Priority 6: Tier 3 Deluxe Barn -> 1 Sheep (8,000g) & 1 Pig (16,000g)
        if (barnHasRoom && barnTier >= 3)
        {
            int sheep = CountOwnedAnimalsMatching(barnAh!, profile.ChildNpcId, t => string.Equals(t, "Sheep", StringComparison.OrdinalIgnoreCase), barnLoc);
            if (sheep < 1)
            {
                buildingKind = "Barn";
                animalType = "Sheep";
                unitCostGold = SheepCostGold;
                isStarterTier = false;
                return true;
            }

            int pigs = CountOwnedAnimalsMatching(barnAh!, profile.ChildNpcId, t => string.Equals(t, "Pig", StringComparison.OrdinalIgnoreCase), barnLoc);
            if (pigs < 1)
            {
                buildingKind = "Barn";
                animalType = "Pig";
                unitCostGold = PigCostGold;
                isStarterTier = false;
                return true;
            }
        }

        // Priority 7 (Act 3 only): progressive extra animals up to the per-building cap, at most one
        // Marnie visit per day. Balanced between Coop and Barn; inside each building the least-owned
        // species unlocked by its tier is chosen (cheapest first on ties).
        if (!profile.IsExpansionActive || Instance.HasFinishedExpansionMarnieVisitToday(profile.ChildNpcId))
            return false;

        bool pickCoop = coopHasRoom && (!barnHasRoom || coopOwned <= barnOwned);
        bool pickBarn = !pickCoop && barnHasRoom;
        if (pickCoop && coopAh != null)
        {
            ResolveBalancedExtraCoopAnimal(coopAh, profile.ChildNpcId, coopTier, out animalType, out unitCostGold, coopLoc);
            buildingKind = "Coop";
            isExpansionExtra = true;
            return !string.IsNullOrWhiteSpace(animalType);
        }
        if (pickBarn && barnAh != null)
        {
            ResolveBalancedExtraBarnAnimal(barnAh, profile.ChildNpcId, barnTier, out animalType, out unitCostGold, barnLoc);
            buildingKind = "Barn";
            isExpansionExtra = true;
            return !string.IsNullOrWhiteSpace(animalType);
        }

        return false;
    }

    private static void ResolveBalancedExtraCoopAnimal(AnimalHouse coopAh, string childNpcId, int coopTier, out string animalType, out int unitCostGold, GameLocation? buildingLoc = null)
    {
        int chickens = CountOwnedAnimalsMatching(coopAh, childNpcId, t => t.Contains("Chicken", StringComparison.OrdinalIgnoreCase), buildingLoc);
        animalType = chickens % 2 == 0 ? "White Chicken" : "Brown Chicken";
        unitCostGold = ChickenCostGold;
        int best = chickens;

        if (coopTier >= 2)
        {
            int ducks = CountOwnedAnimalsMatching(coopAh, childNpcId, t => string.Equals(t, "Duck", StringComparison.OrdinalIgnoreCase), buildingLoc);
            if (ducks < best)
            {
                best = ducks;
                animalType = "Duck";
                unitCostGold = DuckCostGold;
            }
        }
        if (coopTier >= 3)
        {
            int rabbits = CountOwnedAnimalsMatching(coopAh, childNpcId, t => string.Equals(t, "Rabbit", StringComparison.OrdinalIgnoreCase), buildingLoc);
            if (rabbits < best)
            {
                animalType = "Rabbit";
                unitCostGold = RabbitCostGold;
            }
        }
    }

    private static void ResolveBalancedExtraBarnAnimal(AnimalHouse barnAh, string childNpcId, int barnTier, out string animalType, out int unitCostGold, GameLocation? buildingLoc = null)
    {
        int cows = CountOwnedAnimalsMatching(barnAh, childNpcId, t => t.Contains("Cow", StringComparison.OrdinalIgnoreCase), buildingLoc);
        animalType = cows % 2 == 0 ? "White Cow" : "Brown Cow";
        unitCostGold = CowCostGold;
        int best = cows;

        if (barnTier >= 2)
        {
            int goats = CountOwnedAnimalsMatching(barnAh, childNpcId, t => string.Equals(t, "Goat", StringComparison.OrdinalIgnoreCase), buildingLoc);
            if (goats < best)
            {
                best = goats;
                animalType = "Goat";
                unitCostGold = GoatCostGold;
            }
        }
        if (barnTier >= 3)
        {
            int sheep = CountOwnedAnimalsMatching(barnAh, childNpcId, t => string.Equals(t, "Sheep", StringComparison.OrdinalIgnoreCase), buildingLoc);
            if (sheep < best)
            {
                best = sheep;
                animalType = "Sheep";
                unitCostGold = SheepCostGold;
            }
            int pigs = CountOwnedAnimalsMatching(barnAh, childNpcId, t => string.Equals(t, "Pig", StringComparison.OrdinalIgnoreCase), buildingLoc);
            if (pigs < best)
            {
                animalType = "Pig";
                unitCostGold = PigCostGold;
            }
        }
    }

    /// <summary>
    /// True once the child already completed today's Act 3 progressive Marnie visit, so the schedule never
    /// loops back to Marnie's Ranch on the same day (cleared on day start / title / save load).
    /// </summary>
    public bool HasFinishedExpansionMarnieVisitToday(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _expansionMarnieVisitDoneToday.Contains(childNpcId);
    }

    /// <summary>
    /// Operating reserve so home decoration does not spend savings needed for the child's
    /// next starter Coop chicken (800g) or Barn cow (1,500g).
    /// </summary>
    public static int GetNextAnimalOperatingReserveGold(GrownChildProfile? profile)
    {
        if (TryGetNextNeededMarnieAnimal(profile, out _, out _, out int unitCost, out bool isStarterTier) && isStarterTier)
            return unitCost;
        return 0;
    }

    /// <summary>
    /// Returns true ONLY when the child has a finished Coop/Barn with free space for their next
    /// linear animal AND has enough real SavingsGold to buy it (non-starter purchases must also keep
    /// <see cref="NonStarterAnimalOperatingReserveGold"/> after paying).
    /// </summary>
    public static bool TryGetPendingMarnieAnimalPurchaseKind(GrownChildProfile? profile, out string kind)
    {
        kind = string.Empty;
        if (!TryGetNextNeededMarnieAnimal(profile, out string neededKind, out _, out int unitCostGold, out bool isStarter))
            return false;
        if (profile == null || profile.SavingsGold < GetRequiredSavingsForMarnieAnimal(unitCostGold, isStarter))
            return false;

        kind = neededKind;
        return true;
    }

    public bool CompleteMarnieStarterAnimalPurchase(
        GrownChildProfile profile,
        string kind,
        NPC? npc,
        bool silentBackground,
        ulong gameTick)
    {
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;
        if (!GrownChildHouseholdRoutineService.IsMarnieOpenToday())
            return false;
        if (silentBackground && _didMarnieShopToday.Contains(profile.ChildNpcId))
            return false;
        // v9.1.1 (Q10): same-day player sales are detected right before paying
        ReconcilePlayerSoldAnimals(profile);

        int boughtCount = 0;
        int totalPaid = 0;
        int expansionExtrasBought = 0;
        var kinds = new Dictionary<string, int>(StringComparer.Ordinal);
        bool boughtAnyCoop = false;
        bool boughtAnyBarn = false;
        string primaryBuildingKind = string.IsNullOrWhiteSpace(kind) ? "Coop" : kind;

        // Buy along the child's linear ranch wishlist with real SavingsGold (0 free animals!):
        // starters at exact vanilla price; later animals only while the operating reserve stays intact;
        // Act 3 extras progressively (max MaxExpansionExtraAnimalsPerVisit per visit).
        for (int guard = 0; guard < 8; guard++)
        {
            if (!TryGetNextNeededMarnieAnimal(profile, out string bKind, out string animalType, out int unitCost, out bool isStarterStep, out bool isExtraStep))
                break;
            if (isExtraStep && expansionExtrasBought >= MaxExpansionExtraAnimalsPerVisit)
                break;
            if (profile.SavingsGold < GetRequiredSavingsForMarnieAnimal(unitCost, isStarterStep))
                break;

            bool isBarnPurchase = string.Equals(bKind, "Barn", StringComparison.OrdinalIgnoreCase);
            if (!TryResolveOwnedRanchBuildingForMarnie(profile, bKind, out var bLoc, out var bldg)
                || bLoc?.buildings == null
                || bldg == null
                || !bLoc.buildings.Contains(bldg)
                || bldg.daysOfConstructionLeft.Value > 0
                || bldg.GetIndoors() is not AnimalHouse ah
                || ah.isFull())
            {
                break;
            }

            // Deduct gold ONLY after AdoptChildAnimal verifies the animal is physically registered in ah!
            if (!AdoptChildAnimal(ah, profile, animalType, isCoop: !isBarnPurchase))
                break;

            profile.SavingsGold = Math.Max(0, profile.SavingsGold - unitCost);
            totalPaid += unitCost;
            boughtCount++;
            kinds[animalType] = kinds.GetValueOrDefault(animalType) + 1;
            if (isExtraStep)
                expansionExtrasBought++;
            if (boughtCount == 1)
                primaryBuildingKind = bKind;
            if (isBarnPurchase)
                boughtAnyBarn = true;
            else
                boughtAnyCoop = true;

            RefillOwnTroughs(ah);
        }

        if (boughtCount == 0)
        {
            string syncedPending = TryGetPendingMarnieAnimalPurchaseKind(profile, out string nextK) ? nextK : string.Empty;
            if (!string.Equals(profile.PendingMarnieAnimalPurchaseKind ?? string.Empty, syncedPending, StringComparison.OrdinalIgnoreCase))
            {
                profile.PendingMarnieAnimalPurchaseKind = syncedPending;
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }
            return false;
        }

        if (boughtAnyBarn && profile.GrowthStage < 3)
            profile.GrowthStage = 3;

        // Any completed Act 3 purchase visit closes today's progressive window (no same-day Marnie loop).
        if (profile.IsExpansionActive)
            _expansionMarnieVisitDoneToday.Add(profile.ChildNpcId);

        profile.LastMarnieVisitTotalDay = Game1.Date.TotalDays;
        profile.PendingMarnieAnimalPurchaseKind = TryGetPendingMarnieAnimalPurchaseKind(profile, out string nextPending)
            ? nextPending
            : string.Empty;
        _didMarnieShopToday.Add(profile.ChildNpcId);

        bool primaryIsBarn = boughtAnyBarn && (!boughtAnyCoop || string.Equals(primaryBuildingKind, "Barn", StringComparison.OrdinalIgnoreCase));
        string coopLabel = I18n.Get("grown_child.ranch_place.building.coop");
        string barnLabel = I18n.Get("grown_child.ranch_place.building.barn");
        string buildingLabel = primaryIsBarn ? barnLabel : coopLabel;
        if (totalPaid > 0)
        {
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                -totalPaid,
                "buy_animals",
                LedgerWords.Animals(kinds),
                notifyParentIfSale: false);
        }
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new
        {
            childName = profile.DisplayName,
            parentTitle,
            building = buildingLabel,
            count = boughtCount.ToString(),
            cost = totalPaid.ToString("N0")
        };

        if (!silentBackground && npc != null && npc.currentLocation != null)
        {
            npc.faceDirection(0);
            npc.doEmote(20);
            if (Game1.currentLocation == npc.currentLocation)
            {
                try
                {
                    npc.currentLocation.playSound("coin");
                    npc.currentLocation.playSound("dwop");
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Marnie] Purchase sound skipped: {ex.Message}", LogLevel.Trace);
                }
            }
            string bubbleKey = boughtCount == 1
                ? "grown_child.ranch.marnie_bought_one"
                : "grown_child.ranch.marnie_bought_many";
            string bubble = I18n.Get(bubbleKey, tokens);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, bubble, 4600);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4600, isPrioritySpeech: true);

            DelayedAction.functionAfterDelay(() =>
            {
                try
                {
                    if (!Context.IsWorldReady || !Context.IsMainPlayer || npc == null || npc.IsInvisible)
                        return;
                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                    GrownChildHouseholdRoutineService.Instance.ApplyScheduleStepForChild(npc, profile, forceReapply: true);
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Marnie] Post-purchase schedule refresh failed for '{profile.DisplayName}': {ex.Message}", LogLevel.Debug);
                }
            }, 2400);
        }

        string hudKey = boughtCount == 1
            ? "grown_child.ranch.hud_marnie_bought_one"
            : "grown_child.ranch.hud_marnie_bought_many";
        string hudText = I18n.Get(hudKey, tokens);
        if (owner == null || owner.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
            Game1.addHUDMessage(new HudNotice(hudText, HUDMessage.achievement_type));
        else
            ModEntry.MultiplayerSync?.SendPrivateNotice(owner.UniqueMultiplayerID, hudText, isError: false, hudType: HUDMessage.achievement_type);

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Marnie] '{profile.DisplayName}' purchased {boughtCount} animal(s) at Marnie's Ranch (paid={totalPaid}g, remainingSavings={profile.SavingsGold}g, background={silentBackground}).",
            LogLevel.Info);
        return true;
    }

    public void EnsureStarterAnimalsAndGrowth(GrownChildProfile profile, bool allowSpawnInitialStarters = false)
    {
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return;

        bool tierChanged = false;

        // 1. Coop tier sync (in normal gameplay, 0 free animals ever spawn at dawn; child buys every animal linearly at Marnie's Ranch!
        //    allowSpawnInitialStarters == true is reserved strictly for explicit instant-build QA commands.)
        var coop = FindOwnedCoop(profile);
        if (coop != null && coop.daysOfConstructionLeft.Value <= 0 && coop.GetIndoors() is AnimalHouse coopAh)
        {
            int coopTier = GetBuildingTier(coop, isBarn: false);
            if (profile.CoopTier != coopTier)
            {
                profile.CoopTier = coopTier;
                tierChanged = true;
            }

            if (allowSpawnInitialStarters)
            {
                int ownCoopCount = CountOwnedAnimalsInHouse(coopAh, profile.ChildNpcId);
                if (ownCoopCount == 0)
                {
                    AdoptChildAnimal(coopAh, profile, "White Chicken", isCoop: true);
                    AdoptChildAnimal(coopAh, profile, "Brown Chicken", isCoop: true);
                    RefillOwnTroughs(coopAh);
                    ownCoopCount = CountOwnedAnimalsInHouse(coopAh, profile.ChildNpcId);
                }

                if (ownCoopCount > 0 && coopTier >= 2 && !coopAh.isFull())
                {
                    int duckCount = CountOwnedAnimalType(profile, "Duck");
                    while (duckCount < 2 && !coopAh.isFull())
                    {
                        if (!AdoptChildAnimal(coopAh, profile, "Duck", isCoop: true)) break;
                        duckCount++;
                    }
                    RefillOwnTroughs(coopAh);
                }

                if (ownCoopCount > 0 && coopTier >= 3 && !coopAh.isFull())
                {
                    int rabbitCount = CountOwnedAnimalType(profile, "Rabbit");
                    while (rabbitCount < 2 && !coopAh.isFull())
                    {
                        if (!AdoptChildAnimal(coopAh, profile, "Rabbit", isCoop: true)) break;
                        rabbitCount++;
                    }
                    RefillOwnTroughs(coopAh);
                }
            }
        }

        // 2. Barn tier sync (0 free animals in normal gameplay; allowSpawnInitialStarters == true only for explicit QA instant-build)
        var barn = FindOwnedBarn(profile);
        if (barn != null && barn.daysOfConstructionLeft.Value <= 0 && barn.GetIndoors() is AnimalHouse barnAh)
        {
            int barnTier = GetBuildingTier(barn, isBarn: true);
            if (profile.BarnTier != barnTier)
            {
                profile.BarnTier = barnTier;
                tierChanged = true;
            }
            if (profile.GrowthStage < 3)
            {
                profile.GrowthStage = 3;
                tierChanged = true;
            }

            if (allowSpawnInitialStarters)
            {
                int ownBarnCount = CountOwnedAnimalsInHouse(barnAh, profile.ChildNpcId);
                if (ownBarnCount == 0)
                {
                    AdoptChildAnimal(barnAh, profile, "White Cow", isCoop: false);
                    AdoptChildAnimal(barnAh, profile, "Brown Cow", isCoop: false);
                    RefillOwnTroughs(barnAh);
                    ownBarnCount = CountOwnedAnimalsInHouse(barnAh, profile.ChildNpcId);
                }

                if (ownBarnCount > 0 && barnTier >= 2 && !barnAh.isFull())
                {
                    int goatCount = CountOwnedAnimalType(profile, "Goat");
                    while (goatCount < 2 && !barnAh.isFull())
                    {
                        if (!AdoptChildAnimal(barnAh, profile, "Goat", isCoop: false)) break;
                        goatCount++;
                    }
                    RefillOwnTroughs(barnAh);
                }

                if (ownBarnCount > 0 && barnTier >= 3 && !barnAh.isFull())
                {
                    if (!HasOwnedAnimalType(profile, "Sheep") && !barnAh.isFull())
                        AdoptChildAnimal(barnAh, profile, "Sheep", isCoop: false);
                    if (!HasOwnedAnimalType(profile, "Pig") && !barnAh.isFull())
                        AdoptChildAnimal(barnAh, profile, "Pig", isCoop: false);
                    RefillOwnTroughs(barnAh);
                }
            }
        }

        string desiredPendingMarnie = TryGetPendingMarnieAnimalPurchaseKind(profile, out string affordableKind)
            ? affordableKind
            : string.Empty;
        if (!string.Equals(profile.PendingMarnieAnimalPurchaseKind ?? string.Empty, desiredPendingMarnie, StringComparison.OrdinalIgnoreCase))
        {
            profile.PendingMarnieAnimalPurchaseKind = desiredPendingMarnie;
            tierChanged = true;
        }

        if (tierChanged)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
    }

    private static bool AdoptChildAnimal(AnimalHouse ah, GrownChildProfile profile, string animalType, bool isCoop)
    {
        if (ah == null || ah.isFull())
            return false;

        try
        {
            long id = Game1.Multiplayer.getNewID();
            long ownerId = profile.OwnerFarmerId != 0L ? profile.OwnerFarmerId : (Game1.MasterPlayer?.UniqueMultiplayerID ?? 0L);
            var animal = new FarmAnimal(animalType, id, ownerId);

            string[] namePool = isCoop ? CoopAnimalNameKeys : BarnAnimalNameKeys;
            int idx = (ah.animalsThatLiveHere.Count + Math.Abs(profile.SlotIndex)) % namePool.Length;
            string localizedName = I18n.Get($"grown_child.ranch.animal_name.{namePool[idx]}");
            if (string.IsNullOrWhiteSpace(localizedName) || localizedName.Contains("grown_child.ranch"))
                localizedName = animalType;

            // Ensure unique animal name in save
            var existingNames = new HashSet<string>(
                GetOwnedAnimals(profile).Select(x => x.Animal.Name ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);
            if (existingNames.Contains(localizedName))
                localizedName = $"{localizedName} {ah.animalsThatLiveHere.Count + 1}";

            animal.Name = localizedName;
            animal.displayName = localizedName;
            animal.modData[AnimalOwnerModDataKey] = profile.ChildNpcId;
            animal.happiness.Value = Math.Max(animal.happiness.Value, 180);

            ah.adoptAnimal(animal);
            bool verifiedAdopted = ah.animalsThatLiveHere.Contains(id) || ah.animals.ContainsKey(id);
            if (!verifiedAdopted)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] adoptAnimal('{animalType}') did not register animal {id} inside '{ah.NameOrUniqueName}'; aborting charge.", LogLevel.Warn);
                return false;
            }
            profile.TrackedOwnedAnimalIds ??= new List<long>();
            if (!profile.TrackedOwnedAnimalIds.Contains(id))
                profile.TrackedOwnedAnimalIds.Add(id);
            return true;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Failed to adopt '{animalType}' for '{profile.DisplayName}': {ex.Message}", LogLevel.Warn);
            return false;
        }
    }

    private static int CountOwnedAnimalsInHouse(AnimalHouse ah, string childNpcId, GameLocation? buildingLoc = null)
    {
        int count = 0;
        var parentLoc = buildingLoc ?? ah.GetParentLocation() ?? Game1.getFarm();
        foreach (long aid in ah.animalsThatLiveHere)
        {
            FarmAnimal? found = null;
            if (ah.animals.TryGetValue(aid, out var inAh)) found = inAh;
            else if (parentLoc != null && parentLoc.animals.TryGetValue(aid, out var onFarm)) found = onFarm;
            if (IsOwnedChildAnimal(found, childNpcId))
                count++;
        }
        return count;
    }

    internal static bool HasOwnedAnimalType(GrownChildProfile profile, string typeName)
    {
        return CountOwnedAnimalType(profile, typeName) > 0;
    }

    /// <summary>v9.4.1 Same check for a whole family of animals ("White Chicken", "Brown Chicken", "Void Chicken"...).</summary>
    internal static bool HasOwnedAnimalNamedLike(GrownChildProfile profile, string family, string otherFamily)
    {
        FillOwnedAnimals(profile, s_ownedAnimalsScratch);
        bool found = false;
        for (int i = 0; i < s_ownedAnimalsScratch.Count && !found; i++)
        {
            string type = s_ownedAnimalsScratch[i].Animal.type.Value ?? string.Empty;
            found = type.Contains(family, StringComparison.OrdinalIgnoreCase) || type.Contains(otherFamily, StringComparison.OrdinalIgnoreCase);
        }
        s_ownedAnimalsScratch.Clear();
        return found;
    }

    private static int CountOwnedAnimalType(GrownChildProfile profile, string typeName)
    {
        // Reusable buffer + plain loop: no per-call List / HashSet / LINQ closure
        FillOwnedAnimals(profile, s_ownedAnimalsScratch);
        int count = 0;
        for (int i = 0; i < s_ownedAnimalsScratch.Count; i++)
        {
            if (string.Equals(s_ownedAnimalsScratch[i].Animal.type.Value, typeName, StringComparison.OrdinalIgnoreCase))
                count++;
        }
        s_ownedAnimalsScratch.Clear();
        return count;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Update Loop: Quiet-Moment Requests + Physical Walking Ranch Routine
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>v9.3.11 Same petting rules as the child (friendship +15, happiness +36), shared with the married partner.</summary>
    internal static bool PetOwnedChildAnimalShared(FarmAnimal? animal, GameLocation? loc, bool showEmote)
        => PetOwnedChildAnimal(animal, loc, showEmote);

    private static bool PetOwnedChildAnimal(FarmAnimal? animal, GameLocation? loc, bool showEmote)
    {
        if (animal == null || animal.wasPet.Value)
            return false;

        animal.wasPet.Value = true;
        animal.friendshipTowardFarmer.Value = Math.Min(1000, animal.friendshipTowardFarmer.Value + 15);
        animal.happiness.Value = Math.Min(255, animal.happiness.Value + 36);
        if (showEmote && loc != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc))
            animal.doEmote(20);
        return true;
    }

    public int RunOffscreenDailyRanchCare(GameLocation farm, GrownChildProfile profile, ulong gameTick)
    {
        if (!Context.IsMainPlayer || farm == null || profile == null || !profile.IsIndependent)
            return 0;
        if (!GrownChildTerritoryHelper.CanPerformRanching(profile))
            return 0;

        bool collectNow = !_didCollectedToday.Contains(profile.ChildNpcId);
        int cared = EnsureAllOwnedAnimalsCaredForToday(farm, profile, npc: null, gameTick, collectAndShip: collectNow);
        if (cared > 0 || !collectNow)
        {
            _ranMorningRoutineToday.Add(profile.ChildNpcId);
            _ranGuaranteedCareSweepToday.Add(profile.ChildNpcId);
        }
        return cared;
    }

    private int EnsureAllOwnedAnimalsCaredForToday(GameLocation farm, GrownChildProfile profile, NPC? npc, ulong gameTick, bool collectAndShip)
    {
        int actions = 0;
        var buildings = new List<Building>(2);
        TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false);
        TryResolveOwnedRanchBuilding(profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: false);
        if (coop != null && coop.daysOfConstructionLeft.Value <= 0) buildings.Add(coop);
        if (barn != null && barn.daysOfConstructionLeft.Value <= 0) buildings.Add(barn);

        foreach (var b in buildings)
        {
            if (b.GetIndoors() is AnimalHouse ah)
            {
                RefillOwnTroughs(ah);
                foreach (var a in ah.animals.Values)
                {
                    if (!IsOwnedChildAnimal(a, profile.ChildNpcId))
                        continue;
                    if (PetOwnedChildAnimal(a, ah, showEmote: true))
                        actions++;
                }
            }
        }

        void PetOutdoorAnimalsInLocation(GameLocation? loc)
        {
            if (loc?.animals == null)
                return;
            foreach (var a in loc.animals.Values)
            {
                if (!IsOwnedChildAnimal(a, profile.ChildNpcId))
                    continue;
                if (PetOwnedChildAnimal(a, loc, showEmote: true))
                    actions++;
            }
        }

        PetOutdoorAnimalsInLocation(farm);
        if (coopLoc != null && !ReferenceEquals(coopLoc, farm))
            PetOutdoorAnimalsInLocation(coopLoc);
        if (barnLoc != null && !ReferenceEquals(barnLoc, farm) && !ReferenceEquals(barnLoc, coopLoc))
            PetOutdoorAnimalsInLocation(barnLoc);

        if (collectAndShip && !_didCollectedToday.Contains(profile.ChildNpcId))
        {
            var (count, gold, sampleQid) = HarvestOwnRanchProduce(farm, profile, grantImmediatelyIfFar: true, out _, out _);
            if (count > 0 || sampleQid.Length > 0)
            {
                _didCollectedToday.Add(profile.ChildNpcId);
                if (count > 0)
                    CreditRanchSale(farm, npc, profile, count, gold, gameTick, forceBubble: false);
                TryShareFreshRanchGiftWithParent(profile, sampleQid);
                actions += count;
            }
        }

        return actions;
    }

    private int EnqueueMorningRanchRoutine(GameLocation farm, NPC npc, GrownChildProfile profile, ulong gameTick, bool forceCollect)
    {
        var queue = new Queue<RanchWorkOrder>();
        bool isRaining = Game1.IsRainingHere(farm);
        bool isWinter = string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);

        // Physical morning walk orders apply ONLY to buildings physically located on THIS map (farm);
        // any legacy buildings left on another map are cared for safely by the daily care sweep without cross-map tile paths!
        var buildings = new List<Building>();
        if (TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: true)
            && coop != null && coop.daysOfConstructionLeft.Value <= 0 && ReferenceEquals(coopLoc, farm))
            buildings.Add(coop);
        if (TryResolveOwnedRanchBuilding(profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: true)
            && barn != null && barn.daysOfConstructionLeft.Value <= 0 && ReferenceEquals(barnLoc, farm))
            buildings.Add(barn);

        // 1. Refill troughs inside own buildings (child buys own hay at Marnie — never steals player silo hay!)
        foreach (var b in buildings)
        {
            bool willOpenDoor = !isRaining && !isWinter && !b.animalDoorOpen.Value;

            if (b.GetIndoors() is AnimalHouse ah)
            {
                RefillOwnTroughs(ah);
                // Only auto-pet indoor animals when doors stay closed (rain/winter); on sunny days let them walk out and be petted physically!
                if (!willOpenDoor && (isRaining || isWinter))
                {
                    foreach (var a in ah.animals.Values)
                    {
                        if (!IsOwnedChildAnimal(a, profile.ChildNpcId))
                            continue;
                        PetOwnedChildAnimal(a, ah, showEmote: true);
                    }
                }
            }

            // Walk to open animal door on sunny non-winter days
            if (willOpenDoor)
            {
                Point doorStand = InFrontOfAnimalDoor(b);
                queue.Enqueue(new RanchWorkOrder
                {
                    Kind = RanchOrderKind.OpenDoor,
                    TargetBuilding = b,
                    TargetTile = doorStand
                });
            }
        }

        // 2. Walk physically to pet any own animals currently outside on Farm
        foreach (var a in farm.animals.Values)
        {
            if (!IsOwnedChildAnimal(a, profile.ChildNpcId) || a.wasPet.Value || _skippedOutdoorAnimalsToday.Contains(a.myID.Value))
                continue;
            queue.Enqueue(new RanchWorkOrder
            {
                Kind = RanchOrderKind.PetOutdoorAnimal,
                TargetAnimalId = a.myID.Value,
                TargetTile = a.TilePoint
            });
        }

        // 3. Collect own produce (strictly inside own tagged Coop/Barn & own tagged animals) and walk to Shipping Bin if <= 26 tiles
        if (forceCollect && !_didCollectedToday.Contains(profile.ChildNpcId))
        {
            var (count, gold, sampleQid) = HarvestOwnRanchProduce(farm, profile, grantImmediatelyIfFar: false, out bool walkToBin, out Point binStand);
            if (count > 0 || sampleQid.Length > 0)
            {
                _didCollectedToday.Add(profile.ChildNpcId);
                if (count <= 0)
                {
                    // only the reserved gift unit was collected: nothing to ship
                }
                else if (walkToBin)
                {
                    queue.Enqueue(new RanchWorkOrder
                    {
                        Kind = RanchOrderKind.SellAtBin,
                        TargetTile = binStand,
                        PendingGold = gold,
                        PendingCount = count
                    });
                }
                else
                {
                    CreditRanchSale(farm, npc, profile, count, gold, gameTick, forceBubble: true);
                }

                TryShareFreshRanchGiftWithParent(profile, sampleQid);
            }
        }

        _orderQueues[profile.ChildNpcId] = queue;
        _activeOrders.Remove(profile.ChildNpcId);
        return queue.Count;
    }

    private void RunIndoorRainOrWinterCare(GameLocation farm, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        EnsureAllOwnedAnimalsCaredForToday(farm, profile, npc, gameTick, collectAndShip: true);
    }

    private void FlushPendingBinSaleIfAny(GameLocation farm, NPC? npc, GrownChildProfile profile, ulong gameTick)
    {
        if (_activeOrders.TryGetValue(profile.ChildNpcId, out var active)
            && active.Kind == RanchOrderKind.SellAtBin
            && active.PendingGold > 0)
        {
            int gold = active.PendingGold;
            int cnt = active.PendingCount;
            active.PendingGold = 0;
            active.PendingCount = 0;
            CreditRanchSale(farm, npc, profile, cnt, gold, gameTick, forceBubble: false);
        }

        if (_orderQueues.TryGetValue(profile.ChildNpcId, out var q) && q.Count > 0)
        {
            foreach (var ord in q)
            {
                if (ord.Kind == RanchOrderKind.SellAtBin && ord.PendingGold > 0)
                {
                    int gold = ord.PendingGold;
                    int cnt = ord.PendingCount;
                    ord.PendingGold = 0;
                    ord.PendingCount = 0;
                    CreditRanchSale(farm, npc, profile, cnt, gold, gameTick, forceBubble: false);
                }
            }
        }
    }

    private void TickPhysicalRanchOrder(GameLocation farm, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (!_activeOrders.TryGetValue(profile.ChildNpcId, out var order))
        {
            if (!_orderQueues.TryGetValue(profile.ChildNpcId, out var q) || q.Count == 0)
            {
                _orderQueues.Remove(profile.ChildNpcId);
                return;
            }
            order = q.Dequeue();
            _activeOrders[profile.ChildNpcId] = order;
        }

        if (order.PauseUntilTick > 0)
        {
            if (gameTick < order.PauseUntilTick)
                return;
            _activeOrders.Remove(profile.ChildNpcId);
            return;
        }

        // Verify building still exists on Farm and refresh live door tile in case Robin moved it mid-walk
        if (order.Kind is RanchOrderKind.OpenDoor or RanchOrderKind.CloseDoor)
        {
            if (order.TargetBuilding == null
                || !farm.buildings.Contains(order.TargetBuilding)
                || !IsOwnedRanchBuilding(order.TargetBuilding, profile.ChildNpcId))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                return;
            }
            order.TargetTile = order.Kind == RanchOrderKind.CloseDoor ? BesideAnimalDoor(farm, order.TargetBuilding, npc) : InFrontOfAnimalDoor(order.TargetBuilding);
        }

        // Update dynamic tile if chasing a wandering own FarmAnimal
        if (order.Kind == RanchOrderKind.PetOutdoorAnimal)
        {
            if (!farm.animals.TryGetValue(order.TargetAnimalId, out var targetAnimal) || !IsOwnedChildAnimal(targetAnimal, profile.ChildNpcId))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                return;
            }
            order.TargetTile = targetAnimal.TilePoint;
        }

        float dist = Vector2.Distance(npc.Tile, order.TargetTile.ToVector2());
        float arriveDist = order.Kind switch { RanchOrderKind.SellAtBin => 2.4f, RanchOrderKind.CloseDoor => 0.6f, _ => 1.85f };

        if (dist <= arriveDist)
        {
            npc.controller = null;
            npc.Halt();
            if (order.Kind == RanchOrderKind.CloseDoor && IsCallingThemHome(farm, npc, order, gameTick))
            {
                npc.faceDirection(2);
                return;
            }
            npc.faceGeneralDirection(order.TargetTile.ToVector2() * 64f);
            ExecutePhysicalRanchOrder(farm, npc, profile, order, gameTick);
            order.PauseUntilTick = gameTick + 40UL;
            return;
        }

        Point walkGoal = ResolveViewportFreeFarmWalkGoal(farm, order.TargetTile, npc);

        // Evaluate unified NavigationService watchdog BEFORE npc.controller == null branch so stalled orders still get Tier 2 pass-through
        if (order.PathStarted)
        {
            GrownChildNavigationService.Instance.TickNavigationWatchdog(
                npc,
                farm,
                walkGoal,
                gameTick,
                isIntermediateLeg: false,
                profile: profile);
        }

        // Start or recover physical walking (100% viewport-independent for unattended Farm routines!)
        if (!order.PathStarted || npc.controller == null)
        {
            bool started = TryStartViewportFreeFarmPath(farm, npc, walkGoal);
            order.PathStarted = true;
            order.LastTile = npc.Tile;

            if (!started)
            {
                if (GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(farm, npc, profile, order.TargetTile.ToVector2(), gameTick))
                {
                    order.StuckTicks = 0;
                    TryStartViewportFreeFarmPath(farm, npc, walkGoal);
                    return;
                }
                order.StuckTicks += (int)RoutineTickInterval;
            }
        }
        else
        {
            if (Vector2.Distance(npc.Tile, order.LastTile) < 0.08f)
                order.StuckTicks += (int)RoutineTickInterval;
            else
            {
                order.LastTile = npc.Tile;
                order.StuckTicks = 0;
            }
        }

        if (order.StuckTicks >= 45)
        {
            if (GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(farm, npc, profile, order.TargetTile.ToVector2(), gameTick))
            {
                order.StuckTicks = 0;
                order.PathStarted = false;
                return;
            }
            if (order.StuckTicks >= 210)
            {
                // Skip unreachable target gracefully without teleporting and release stale controller/watch
                npc.controller = null;
                npc.Halt();
                GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                if (order.Kind == RanchOrderKind.SellAtBin && order.PendingGold > 0)
                {
                    int gold = order.PendingGold;
                    int cnt = order.PendingCount;
                    order.PendingGold = 0;
                    order.PendingCount = 0;
                    CreditRanchSale(farm, npc, profile, cnt, gold, gameTick, forceBubble: false);
                }
                else if (order.Kind == RanchOrderKind.PetOutdoorAnimal && order.TargetAnimalId != 0)
                {
                    _skippedOutdoorAnimalsToday.Add(order.TargetAnimalId);
                }
                _activeOrders.Remove(profile.ChildNpcId);
            }
        }
    }

    private static Point ResolveViewportFreeFarmWalkGoal(GameLocation farm, Point targetTile, NPC npc)
    {
        if (GrownChildMiniFarmService.IsLocationTileStaticPassable(farm, targetTile.X, targetTile.Y, npc, allowFarmGrassAndFlatDirt: true))
            return targetTile;

        Point best = targetTile;
        int bestDistSq = int.MaxValue;
        for (int r = 1; r <= 2; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    int nx = targetTile.X + dx;
                    int ny = targetTile.Y + dy;
                    if (!GrownChildMiniFarmService.IsLocationTileStaticPassable(farm, nx, ny, npc, allowFarmGrassAndFlatDirt: true))
                        continue;
                    int dSq = (nx - npc.TilePoint.X) * (nx - npc.TilePoint.X) + (ny - npc.TilePoint.Y) * (ny - npc.TilePoint.Y);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        best = new Point(nx, ny);
                    }
                }
            }
            if (bestDistSq < int.MaxValue)
                return best;
        }
        return targetTile;
    }

    private static bool TryStartViewportFreeFarmPath(GameLocation farm, NPC npc, Point walkGoal)
    {
        if (GrownChildNavigationService.Instance.TryAssignPath(npc, farm, walkGoal, avoidOccupiedTiles: true, maxExpansions: 6500))
            return true;

        return GrownChildNavigationService.Instance.TryAssignPath(npc, farm, walkGoal, avoidOccupiedTiles: false, maxExpansions: 6500);
    }

    private void ExecutePhysicalRanchOrder(GameLocation farm, NPC npc, GrownChildProfile profile, RanchWorkOrder order, ulong gameTick)
    {
        switch (order.Kind)
        {
            case RanchOrderKind.OpenDoor:
                if (order.TargetBuilding != null && IsOwnedRanchBuilding(order.TargetBuilding, profile.ChildNpcId))
                {
                    order.TargetBuilding.animalDoorOpen.Value = true;
                    if (Game1.currentLocation == farm)
                        farm.playSound("doorCreak");
                    npc.doEmote(32);
                }
                break;

            case RanchOrderKind.CloseDoor:
                if (order.TargetBuilding is { } house && IsOwnedRanchBuilding(house, profile.ChildNpcId))
                {
                    TuckBuildingAnimalsIndoorsForRelocation(farm, house);
                    if (Game1.currentLocation == farm)
                        farm.playSound("doorCreakReverse");
                    npc.doEmote(20);
                    if (OpenAnimalHouses(farm, profile).Count == 0)
                    {
                        _closedDoorsTonight.Add(profile.ChildNpcId);
                        EnsureAllOwnedAnimalsCaredForToday(farm, profile, npc, gameTick, collectAndShip: !_didCollectedToday.Contains(profile.ChildNpcId));
                    }
                }
                break;

            case RanchOrderKind.PetOutdoorAnimal:
                if (farm.animals.TryGetValue(order.TargetAnimalId, out var animal) && IsOwnedChildAnimal(animal, profile.ChildNpcId))
                {
                    PetOwnedChildAnimal(animal, farm, showEmote: true);
                    npc.doEmote(20);

                    if (Game1.currentLocation == farm && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
                    {
                        string line = I18n.Get("grown_child.ranch.petting_animal", new
                        {
                            animalName = animal.displayName ?? animal.Name,
                            childName = profile.DisplayName
                        });
                        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
                        BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 3600, isPrioritySpeech: false);
                    }
                }
                break;

            case RanchOrderKind.SellAtBin:
                if (order.PendingGold > 0)
                {
                    int gold = order.PendingGold;
                    int cnt = order.PendingCount;
                    order.PendingGold = 0;
                    order.PendingCount = 0;
                    CreditRanchSale(farm, npc, profile, cnt, gold, gameTick, forceBubble: true);
                }
                break;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Own-Only Produce Collection, Sales, Artisan Bonus & Parent Gift Sharing
    // ─────────────────────────────────────────────────────────────────────────

    private (int Count, int Gold, string SampleQid) HarvestOwnRanchProduce(
        GameLocation farm,
        GrownChildProfile profile,
        bool grantImmediatelyIfFar,
        out bool shouldWalkToBin,
        out Point binStandTile)
    {
        shouldWalkToBin = false;
        binStandTile = Point.Zero;
        int totalCount = 0;
        int totalGold = 0;
        // v9.3.11 (D4): with the economy disabled nothing is collected; every product stays in the world for the player
        if (!GrownChildEconomyService.IsEconomyEnabled())
            return (0, 0, string.Empty);

        // v9.3.11: when the 3-day family gift is due, the FIRST real sellable product is reserved for the parent
        // (returned as SampleQid) and is never counted in the sale: one real unit, sold OR given, never both.
        bool giftDue = DynamicMailService.Instance != null
            && (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3;
        string sampleQid = string.Empty;
        void Account(Item product)
        {
            if (giftDue && sampleQid.Length == 0)
            {
                sampleQid = GrownChildHarvestMath.EncodeEntry(product.QualifiedItemId, product.Quality);
                return;
            }
            // v13.1.0 the shop of the child goes first
            if (ShopStore.Put(profile, product) > 0)
            {
                profile.TotalAnimalProductsSold++;
                _didCollectedToday.Add(profile.ChildNpcId);
                return;
            }
            totalCount++;
            totalGold += ComputeProductGold(profile, product.QualifiedItemId, product.Quality);
            if (!_soldThings.TryGetValue(profile.ChildNpcId, out Dictionary<string, int>? things))
                _soldThings[profile.ChildNpcId] = things = new Dictionary<string, int>(StringComparer.Ordinal);
            things[product.QualifiedItemId] = things.GetValueOrDefault(product.QualifiedItemId) + 1;
        }

        // One by one: v9.1.1 (Q07) real ranch produce feeds the child's own artisan machines first (0g, never sold twice)
        void Keep(Item product)
        {
            for (int left = product.Stack; left > 0; left--)
            {
                Item one = product.getOne();
                if (!GrownChildEstateBuilderService.TryDivertRanchProduceToWorkshopPantry(profile, one))
                    Account(one);
            }
        }

        Farmer? parent = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false);

        var ownBuildings = new List<Building>();
        TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false);
        TryResolveOwnedRanchBuilding(profile, "Barn", out var barnLoc, out var barn, currentTerritoryOnly: false);
        if (coop != null && coop.daysOfConstructionLeft.Value <= 0) ownBuildings.Add(coop);
        if (barn != null && barn.daysOfConstructionLeft.Value <= 0) ownBuildings.Add(barn);

        // 1. Collect floor products STRICTLY inside own tagged Coop / Barn
        foreach (var b in ownBuildings)
        {
            if (!IsOwnedRanchBuilding(b, profile.ChildNpcId))
                continue;
            if (b.GetIndoors() is not AnimalHouse ah)
                continue;

            var harvestable = ah.Objects.Pairs
                .Where(p => FarmTaskHelper.IsAnimalProductObject(ah, p.Value))
                .ToList();

            foreach (var kv in harvestable)
            {
                var item = kv.Value;
                ah.Objects.Remove(kv.Key);
                HarvestRules.Grade(item, kv.Key, ah, parent);
                Keep(item);
            }

            // Harvest mature own animals inside AnimalHouse (milk / wool)
            foreach (var animal in ah.animals.Values.ToList())
            {
                if (!IsOwnedChildAnimal(animal, profile.ChildNpcId))
                    continue;
                if (FarmTaskHelper.TryHarvestAnimalProduce(animal, ah) is Item prod)
                    Keep(prod);
            }
        }

        // 2. Harvest mature own animals outside on Farm / building locations (+ any Truffles dug up near own Pigs!)
        var ownPigTilesByLoc = new Dictionary<GameLocation, List<Vector2>>();
        void HarvestOutdoorInLocation(GameLocation? loc)
        {
            if (loc?.animals == null)
                return;
            foreach (var animal in loc.animals.Values.ToList())
            {
                if (!IsOwnedChildAnimal(animal, profile.ChildNpcId))
                    continue;
                if (string.Equals(animal.type.Value, "Pig", StringComparison.OrdinalIgnoreCase))
                {
                    if (!ownPigTilesByLoc.TryGetValue(loc, out var list))
                    {
                        list = new List<Vector2>();
                        ownPigTilesByLoc[loc] = list;
                    }
                    list.Add(animal.Tile);
                }
                if (FarmTaskHelper.TryHarvestAnimalProduce(animal, loc) is Item prod)
                    Keep(prod);
            }
        }

        HarvestOutdoorInLocation(farm);
        if (coopLoc != null && !ReferenceEquals(coopLoc, farm))
            HarvestOutdoorInLocation(coopLoc);
        if (barnLoc != null && !ReferenceEquals(barnLoc, farm) && !ReferenceEquals(barnLoc, coopLoc))
            HarvestOutdoorInLocation(barnLoc);

        var truffleLoc = barnLoc ?? farm;
        bool hasPigs = ownPigTilesByLoc.Count > 0 || (barn != null && HasOwnedAnimalType(profile, "Pig"));
        if (hasPigs && truffleLoc != null)
        {
            Vector2 barnAnchor = barn != null && ReferenceEquals(truffleLoc, barnLoc ?? farm)
                ? new Vector2(barn.tileX.Value + 3, barn.tileY.Value + 4)
                : Vector2.Zero;
            ownPigTilesByLoc.TryGetValue(truffleLoc, out var pigTilesHere);

            // v9.2.1 + v9.3.1 (P3-19): Collect other barns' anchors AND other owners' outdoor pigs so we never
            // steal a truffle closer to another player's/sibling's barn or outdoor pig.
            List<Vector2>? otherBarnAnchors = null;
            if (truffleLoc.buildings != null)
            {
                for (int bi = 0; bi < truffleLoc.buildings.Count; bi++)
                {
                    var ob = truffleLoc.buildings[bi];
                    if (ob == null || ReferenceEquals(ob, barn))
                        continue;
                    if ((ob.buildingType.Value ?? string.Empty).Contains("Barn", StringComparison.OrdinalIgnoreCase))
                    {
                        otherBarnAnchors ??= new List<Vector2>(2);
                        otherBarnAnchors.Add(new Vector2(ob.tileX.Value + 3, ob.tileY.Value + 4));
                    }
                }
            }

            List<Vector2>? otherPigTiles = null;
            if (truffleLoc.animals != null && truffleLoc.animals.Count() > 0)
            {
                foreach (var animal in truffleLoc.animals.Values)
                {
                    if (animal == null || IsOwnedChildAnimal(animal, profile.ChildNpcId))
                        continue;
                    if ((animal.type.Value ?? string.Empty).Contains("Pig", StringComparison.OrdinalIgnoreCase))
                    {
                        otherPigTiles ??= new List<Vector2>(4);
                        otherPigTiles.Add(animal.Tile);
                    }
                }
            }

            var truffles = new List<KeyValuePair<Vector2, StardewValley.Object>>();
            foreach (var kv in truffleLoc.objects.Pairs)
            {
                if (kv.Value == null || !string.Equals(kv.Value.QualifiedItemId, "(O)430", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Never pick up truffles inside a sibling's territory
                if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                    truffleLoc.NameOrUniqueName, new Rectangle((int)kv.Key.X, (int)kv.Key.Y, 1, 1), profile.ChildNpcId, out _))
                {
                    continue;
                }

                float ownDist = float.MaxValue;
                if (pigTilesHere != null)
                {
                    for (int pi = 0; pi < pigTilesHere.Count; pi++)
                    {
                        float d = Vector2.Distance(kv.Key, pigTilesHere[pi]);
                        if (d < ownDist) ownDist = d;
                    }
                }
                if (barnAnchor != Vector2.Zero)
                {
                    float dBarn = Vector2.Distance(kv.Key, barnAnchor);
                    if (dBarn < ownDist) ownDist = dBarn;
                }
                if (ownDist > 10f)
                    continue;

                // Never steal a truffle that lies strictly closer to another child's or player's Barn or outdoor Pig
                bool closerToOtherOwner = false;
                if (otherBarnAnchors != null)
                {
                    for (int oi = 0; oi < otherBarnAnchors.Count; oi++)
                    {
                        if (Vector2.Distance(kv.Key, otherBarnAnchors[oi]) + 0.5f < ownDist)
                        {
                            closerToOtherOwner = true;
                            break;
                        }
                    }
                }
                if (!closerToOtherOwner && otherPigTiles != null)
                {
                    for (int oi = 0; oi < otherPigTiles.Count; oi++)
                    {
                        if (Vector2.Distance(kv.Key, otherPigTiles[oi]) + 0.5f < ownDist)
                        {
                            closerToOtherOwner = true;
                            break;
                        }
                    }
                }
                if (closerToOtherOwner)
                    continue;

                truffles.Add(kv);
            }

            foreach (var tkv in truffles)
            {
                var truf = tkv.Value;
                truffleLoc.objects.Remove(tkv.Key);
                HarvestRules.Grade(truf, tkv.Key, truffleLoc, parent);
                Keep(truf);
            }
        }

        if (totalCount > 0 && !grantImmediatelyIfFar)
        {
            var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            Vector2 bin = GrownChildMiniFarmService.FindNearestShippingBinTile(farm, npc?.Tile ?? Vector2.Zero);
            if (npc != null && bin != Vector2.Zero && Vector2.Distance(npc.Tile, bin) <= 26f)
            {
                shouldWalkToBin = true;
                binStandTile = GrownChildFisherService.ResolveApproachTileForBin(farm, bin.ToPoint(), npc);
            }
        }

        return (totalCount, totalGold, sampleQid);
    }

    // QA Fix B: catalog Mayonnaise Machine (BC)24 / Cheese Press (BC)16 bonuses require the physical child-owned
    // machine (same rule as the Fisher's Worm Bin / Fish Smoker). Scans maps and building interiors at most once
    // every ~10 s per child, never per frame.
    private const ulong RancherMachineScanIntervalTicks = 600;
    private static readonly Dictionary<string, (ulong Tick, bool Mayo, bool Cheese)> s_rancherMachineScan = new(StringComparer.OrdinalIgnoreCase);

    internal static void ClearRancherMachineScanCache() => s_rancherMachineScan.Clear();

    private static int ComputeProductGold(GrownChildProfile profile, string qualifiedId, int quality = 0)
    {
        // v9.3.11 (D1/D8): the real raw product at its neutral price (base x quality x difficulty). No virtual
        // Mayonnaise / Cheese conversion: the child's physical machines process real produce via the workshop pantry.
        _ = profile;
        return Math.Max(0, GrownChildHarvestMath.GetNeutralUnitPrice(qualifiedId, quality, out _));
    }

    /// <summary>
    /// Called on DayEnding before sleep so no collected ranch produce gold is lost if the player sleeps
    /// while a Rancher child is mid-walk to the Farm Shipping Bin.
    /// </summary>
    public void FlushAllPendingBinSalesBeforeSleep()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        var reg = GrownChildRegistryService.Instance;
        ulong nowTick = ModEntry.CurrentTick;

        foreach (var kv in _activeOrders.ToList())
        {
            var order = kv.Value;
            if (order != null && order.Kind == RanchOrderKind.SellAtBin && order.PendingGold > 0
                && reg.TryGetProfile(kv.Key, out var profile) && profile != null)
            {
                var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
                if (terrLoc == null)
                    continue;
                int gold = order.PendingGold;
                int cnt = order.PendingCount;
                order.PendingGold = 0;
                order.PendingCount = 0;
                CreditRanchSale(terrLoc, null, profile, cnt, gold, nowTick, forceBubble: false);
            }
        }
        _activeOrders.Clear();

        foreach (var kv in _orderQueues.ToList())
        {
            if (kv.Value == null || kv.Value.Count == 0)
                continue;
            if (!reg.TryGetProfile(kv.Key, out var profile) || profile == null)
                continue;
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc == null)
                continue;
            while (kv.Value.Count > 0)
            {
                var order = kv.Value.Dequeue();
                if (order != null && order.Kind == RanchOrderKind.SellAtBin && order.PendingGold > 0)
                {
                    int gold = order.PendingGold;
                    int cnt = order.PendingCount;
                    order.PendingGold = 0;
                    order.PendingCount = 0;
                    CreditRanchSale(terrLoc, null, profile, cnt, gold, nowTick, forceBubble: false);
                }
            }
        }
        _orderQueues.Clear();

        // Final bedtime safety sweep: guarantee 0 owned animals go to sleep unpetted, hungry, or with uncollected produce!
        foreach (var prof in reg.GetAllProfiles())
        {
            // v9.1.1 (Q10): a child whose Cottage was demolished (no longer independent) still keeps owned animals;
            // they are fed, petted and their produce sold into the child's savings at bedtime instead of starving.
            bool caresAsIndependent = prof != null && prof.IsIndependent && GrownChildTerritoryHelper.CanPerformRanching(prof);
            bool caresAfterLosingHome = prof != null && !prof.IsIndependent && CountOwnedAnimals(prof) > 0;
            if (prof == null || (!caresAsIndependent && !caresAfterLosingHome))
                continue;
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(prof);
            if (terrLoc != null)
            {
                EnsureAllOwnedAnimalsCaredForToday(terrLoc, prof, npc: null, nowTick, collectAndShip: !_didCollectedToday.Contains(prof.ChildNpcId));
            }
        }
    }

    /// <summary>What has been picked up and not sold yet, for the savings book of each child.</summary>
    private readonly Dictionary<string, Dictionary<string, int>> _soldThings = new(StringComparer.OrdinalIgnoreCase);

    private void CreditRanchSale(GameLocation farm, NPC? npc, GrownChildProfile profile, int count, int gold, ulong gameTick, bool forceBubble)
    {
        // v9.3.11 (N3): no credit while the child economy is disabled (collection is already skipped then)
        if (gold <= 0 || !GrownChildEconomyService.IsEconomyEnabled())
            return;
        profile.SavingsGold += gold;
        profile.TotalGoldEarned += gold;
        profile.TotalAnimalProductsSold += count;
        GrownChildEconomyService.Instance.EvaluateGrowthStageProgression(profile, announce: true);
        GrownChildEconomyService.Instance.RecordLedgerTransaction(
            profile,
            gold,
            "sale_ranch",
            _soldThings.Remove(profile.ChildNpcId, out Dictionary<string, int>? things) ? LedgerWords.Things(things) : string.Empty,
            notifyParentIfSale: true);

        if (npc != null)
        {
            try
            {
                if (Game1.currentLocation == farm)
                    farm.playSound("coin");
                npc.doEmote(20);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            if (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
            {
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get("grown_child.ranch.sold_products", new
                {
                    count = count.ToString(),
                    gold = gold.ToString(),
                    savings = profile.SavingsGold.ToString(),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
                BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4400, isPrioritySpeech: forceBubble);
            }
        }
    }

    private static void TryShareFreshRanchGiftWithParent(GrownChildProfile profile, string sampleQid)
    {
        // v9.3.11 (D8): only the real product reserved today in HarvestOwnRanchProduce, never a virtual Cheese / Mayonnaise / Egg
        if (DynamicMailService.Instance == null || !GrownChildHarvestMath.TryParseEntry(sampleQid, out string giftQid, out int quality))
            return;
        if ((Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) < 3)
            return;

        profile.LastHarvestGiftTotalDay = Game1.Date.TotalDays;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string itemName = ItemRegistry.Create(giftQid, 1, allowNull: true)?.DisplayName ?? giftQid;
        var tokens = new { parentTitle, childName = profile.DisplayName, itemName };

        DynamicMailService.Instance.QueueLetter(
            profile.ChildNpcId,
            I18n.Get("grown_child.ranch.gift_mail_title", tokens),
            I18n.Get("grown_child.ranch.gift_mail_body", tokens),
            itemQualifiedId: giftQid,
            targetPlayerId: owner?.UniqueMultiplayerID ?? 0L,
            syncService: ModEntry.MultiplayerSync,
            itemQuality: quality);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Marnie's Ranch Visit Shopping & Troughs / Doors Helpers
    // ─────────────────────────────────────────────────────────────────────────

    public bool TickMarnieShopBubble(NPC npc, GrownChildProfile profile, ulong gameTick, bool forceBubble = false)
    {
        if (!Context.IsMainPlayer || npc?.currentLocation == null || profile == null)
            return false;

        if (!forceBubble && _didMarnieShopToday.Contains(profile.ChildNpcId))
            return false;

        _didMarnieShopToday.Add(profile.ChildNpcId);
        profile.LastMarnieVisitTotalDay = Game1.Date.TotalDays;

        // Real hay/treats supply expense deducted strictly from SavingsGold ONLY when the child physically owns
        // a Coop/Barn with animals (never based on stale cached profile strings!).
        bool hasAnyPhysicalRanch = TryResolveOwnedRanchBuilding(profile, "Coop", out _, out _, currentTerritoryOnly: false)
            || TryResolveOwnedRanchBuilding(profile, "Barn", out _, out _, currentTerritoryOnly: false);
        int liveAnimalCount = hasAnyPhysicalRanch ? CountOwnedAnimals(profile) : 0;
        // v9.4.1: the paid help at the ranch lasts until the first animal arrives, not only until the Coop is built
        if (liveAnimalCount == 0)
        {
            int errandEarned = Game1.random.Next(120, 221);
            profile.SavingsGold += errandEarned;
            profile.TotalGoldEarned += errandEarned;
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                errandEarned,
                "help_marnie",
                string.Empty,
                notifyParentIfSale: false);
        }
        else if (profile.SavingsGold >= 50)
        {
            int hayBundles = Math.Clamp(Math.Max(1, liveAnimalCount / 2), 1, 3);
            int unitHayPrice = 50; // Exact Marnie's Ranch hay price (50g)
            int maxAffordable = profile.SavingsGold / unitHayPrice;
            int boughtBundles = Math.Min(hayBundles, maxAffordable);
            int cost = boughtBundles * unitHayPrice;
            if (cost > 0)
            {
                profile.SavingsGold = Math.Max(0, profile.SavingsGold - cost);
                GrownChildEconomyService.Instance.RecordLedgerTransaction(
                    profile,
                    -cost,
                    "buy_hay",
                    LedgerWords.Thing("(O)178", boughtBundles),
                    notifyParentIfSale: false);
            }
        }
        else
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        if (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(npc.currentLocation, npc, gameTick))
        {
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string line;
            if (liveAnimalCount == 0)
            {
                line = I18n.Get(HasCompletedCoop(profile)
                    ? "grown_child.ranch.marnie_errand_first_animal"
                    : "grown_child.ranch.marnie_errand_pre_coop", new
                {
                    parentTitle,
                    childName = profile.DisplayName
                });
            }
            else
            {
                int v = 1 + (Math.Abs(Game1.Date.TotalDays + profile.SlotIndex) % 3);
                line = I18n.Get($"grown_child.ranch.marnie_shop.v{v}", new
                {
                    parentTitle,
                    childName = profile.DisplayName
                });
            }
            npc.doEmote(32);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4400, isPrioritySpeech: forceBubble);
            return true;
        }

        return false;
    }

    private static void RefillOwnTroughs(AnimalHouse ah)
    {
        if (ah?.map?.Layers == null || ah.map.Layers.Count == 0)
            return;

        int w = ah.map.Layers[0].LayerWidth;
        int h = ah.map.Layers[0].LayerHeight;
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                if (ah.doesTileHaveProperty(x, y, "Trough", "Back") != null)
                {
                    Vector2 tile = new(x, y);
                    if (!ah.Objects.ContainsKey(tile))
                    {
                        var hay = ItemRegistry.Create<StardewValley.Object>("(O)178");
                        if (hay != null)
                            ah.Objects.Add(tile, hay);
                    }
                }
            }
        }
    }

    /// <summary>v13.0.0 Nobody is left outside: the game leaves an animal without supper, and sad, when its door is closed before it comes in.</summary>
    private static void CloseOwnAnimalDoors(GrownChildProfile profile)
    {
        foreach (var b in new[] { FindOwnedCoop(profile), FindOwnedBarn(profile) })
        {
            if (b != null && b.daysOfConstructionLeft.Value <= 0 && b.animalDoorOpen.Value)
                TuckBuildingAnimalsIndoorsForRelocation(b.GetParentLocation(), b);
        }
    }
}
