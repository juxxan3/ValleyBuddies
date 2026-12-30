using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Systems;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Execution;

/// <summary>How far the evening of somebody at home has come.</summary>
internal sealed class HomeEvening
{
    internal enum Act { Fires, ToKitchen, Cooking, ToTable, Waiting, Supper, Dishes, Free, Together, Embers, Over, Dozing }

    internal Act Now;

    /// <summary>The fires that are still to be lit, and the ones that were: whoever lights them puts them out.</summary>
    internal readonly List<Furniture> Fires = new(), Lit = new();
    internal Furniture? Table;
    internal Supper? Supper;
    internal string? Crop;
    internal Vector2? Seat;

    /// <summary>The chair of the farmer, when there is no other. While nobody is home, whoever waits can use it.</summary>
    internal Vector2? OnlySeat;
    internal Point Stand;
    internal bool IsSeated, IsAlone;
    internal ulong Until, NextSign;
    internal int Calls, ServedAt;

    /// <summary>They stayed at the table to wait for the farmer, so tonight nobody sends them to bed at the usual time.</summary>
    internal bool WaitsUp, WasAsleep;
    internal ulong SeenAt;
    internal bool IsUp => WaitsUp && Now is Act.Dozing or Act.Waiting or Act.Supper or Act.Embers;
}

/// <summary>
/// The evening at home. From six o'clock the house comes alive: the fire is lit, dinner is cooked and taken to the table, it is
/// eaten together or kept for whoever comes back late, and there is something to do afterwards.
/// </summary>
public sealed partial class NpcActionExecutor
{
    private const int LastCooking = 2030, KeptAt = 2040, EmbersAt = 2210;
    private const string WaitedKey = "juxxan3.ValleyBuddies/waitedUp";

    /// <summary>True while the evening is telling them what to do. When it is not, they do what they always did at home.</summary>
    private bool TickSpouseEvening(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, ulong gameTick)
    {
        if (!EveningModule.IsOn || Game1.timeOfDay < 1800)
            return false;
        HomeEvening evening = state.Evening ??= BeginEvening(owner, spouse, state, house);
        if (Game1.timeOfDay >= EmbersAt && evening.Now is HomeEvening.Act.Free or HomeEvening.Act.Together && Game1.timeOfDay >= EmbersAt)
            evening.Now = evening.Lit.Count > 0 ? HomeEvening.Act.Embers : HomeEvening.Act.Over;

        // whoever waited for them does not stay at the table when the farmer is already in bed
        if (evening.WaitsUp && evening.Now is HomeEvening.Act.Dozing or HomeEvening.Act.Waiting && owner.isInBed.Value && ReferenceEquals(owner.currentLocation, house))
        {
            evening.Supper = evening.Supper! with { Stage = SupperStage.Kept };
            Supper.Put(spouse, evening.Supper);
            OffToBed(spouse, state, evening);
            return true;
        }

        switch (evening.Now)
        {
            case HomeEvening.Act.Fires:
                LightFires(owner, spouse, state, house, evening, gameTick);
                return true;
            case HomeEvening.Act.ToKitchen:
            case HomeEvening.Act.Cooking:
                CookSupper(owner, spouse, state, house, evening, gameTick);
                return true;
            case HomeEvening.Act.ToTable:
                TakeSupperToTable(owner, spouse, state, house, evening, gameTick);
                return true;
            case HomeEvening.Act.Waiting:
                WaitAtTable(owner, spouse, state, evening, gameTick);
                return true;
            case HomeEvening.Act.Dozing:
                DozeAtTable(owner, spouse, state, house, evening, gameTick);
                return true;
            case HomeEvening.Act.Supper:
                if (gameTick < evening.Until)
                    return true;
                bool isLate = evening.WaitsUp && Game1.timeOfDay >= EmbersAt;
                evening.Supper = evening.Supper! with { Stage = SupperStage.Eaten, AreTheirsEaten = true, Wish = isLate ? EveningPlan.None : EveningPlans.WishOf(spouse) };
                Supper.Put(spouse, evening.Supper);
                TellTheDay(owner, spouse, state);
                if (isLate)
                    OffToBed(spouse, state, evening);
                else
                    Go(evening, HomeEvening.Act.Dishes);
                state.NextActionTick = gameTick + 260;
                return true;
            case HomeEvening.Act.Dishes:
                WashDishes(owner, spouse, state, house, evening, gameTick);
                return true;
            case HomeEvening.Act.Together:
                // a film, a game: they do not get up in the middle of it
                spouse.Halt();
                spouse.controller = null;
                if (gameTick >= evening.Until)
                    Go(evening, HomeEvening.Act.Free);
                return true;
            case HomeEvening.Act.Embers:
                PutOutFires(spouse, state, house, evening, gameTick);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether they are waiting for the farmer at the table tonight, or having dinner with them very late.</summary>
    internal bool IsUpTonight(string who) => EveningModule.IsOn && Game1.timeOfDay >= 1800 && _spouseHomeStates.TryGetValue(who, out SpouseHomeState? state) && state.Evening is { IsUp: true };

    private static void Go(HomeEvening evening, HomeEvening.Act act)
    {
        evening.Now = act;
        evening.Until = 0;
    }

    private HomeEvening BeginEvening(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house)
    {
        NpcAnimationService.StopAnimationCleanly(spouse);
        spouse.Halt();
        spouse.controller = null;
        state.CurrentNavTarget = null;
        state.IndoorStage = IndoorBlockStage.WalkingToSpot;
        WriteDay(spouse, state);

        var evening = new HomeEvening();
        // nobody lights a fire on a summer night, unless it rains
        if (Game1.season != Season.Summer || Game1.isRaining)
        {
            evening.Fires.AddRange(house.furniture.Where(static each => each.furniture_type.Value == Furniture.fireplace && !each.isOn.Value).OrderBy(each => Vector2.DistanceSquared(each.TileLocation, spouse.Tile)).Take(3));
        }
        // in a house with more than one, a single dinner is enough
        bool isCooked = _spouseHomeStates.Values.Any(other => !ReferenceEquals(other, state) && other.OwnerFarmerId == owner.UniqueMultiplayerID && other.Evening?.Supper != null);
        evening.IsAlone = isCooked || Game1.timeOfDay > LastCooking;
        ModEntry.ModMonitor?.Log($"[Evening] {spouse.Name} begins the evening at {Game1.timeOfDay}: {evening.Fires.Count} fire(s) to light, {(evening.IsAlone ? "no dinner to cook" : "dinner to cook")}.", LogLevel.Debug);
        return evening;
    }

    /// <summary>What they did today, for whoever asks them at night.</summary>
    private static void WriteDay(NPC spouse, SpouseHomeState state) =>
        new DayFacts(state.WateredCount + state.GreenhouseWateredCount, state.PettedCount, state.CollectedAnimalProductsCount, state.HarvestedCount + state.GreenhouseHarvestedCount,
            state.HasCompletedTownOutingToday, state.PickedToday.FirstOrDefault() ?? string.Empty, state.Kept).Write(spouse);

    private static void Say(Farmer owner, NPC spouse, string key, int ms = 3800, string dish = "", string crop = "", int many = 1)
    {
        if (!ReferenceEquals(owner.currentLocation, spouse.currentLocation) || Vector2.Distance(owner.Tile, spouse.Tile) > 16f)
            return;
        string words = EveningModule.Line(spouse, key, new { playerName = EveningModule.NameFor(spouse, owner), npcName = spouse.displayName, dish, crop }, many);
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, words, ms);
    }

    private static string NameOf(string? id) => string.IsNullOrEmpty(id) ? string.Empty : ItemRegistry.GetDataOrErrorItem(id).DisplayName;

    // ------------------------------------------------------------------ what was agreed last night
    /// <summary>
    /// The promises that do not belong to the farm nor to the kitchen: going with the farmer as soon as they get up, and putting
    /// the chests in order after breakfast. The others are kept where that work is done.
    /// </summary>
    private bool KeepPromise(Farmer owner, NPC spouse, SpouseHomeState state)
    {
        if (state.Kept != Promise.None || Game1.timeOfDay >= 1200 || state.BedSlideOutTargetPixel != null || Game1.eventUp)
            return false;
        Promise promise = Tomorrow.Of(owner, spouse.Name);
        if (promise == Promise.Together && ReferenceEquals(spouse.currentLocation, owner.currentLocation) && ModEntry.CurrentTick >= _dayStartedTick + 200 && !owner.isInBed.Value)
        {
            state.Kept = promise;
            StartFollowDirectly(spouse, owner);
            Say(owner, spouse, "promise.start.together", 4600);
            return true;
        }
        if (promise == Promise.Water && Game1.IsRainingHere(Game1.getFarm()) && ModEntry.CurrentTick >= _dayStartedTick + 300 && !spouse.isSleeping.Value)
        {
            // the sky did it for them
            state.Kept = promise;
            Say(owner, spouse, "promise.start.rain", 5200);
            return false;
        }
        if (promise == Promise.Chests && Game1.timeOfDay >= 800 && spouse.currentLocation is FarmHouse && !state.HasTownOutingToday && Systems.Tidy.TidyModule.IsOn)
        {
            state.Kept = promise;
            Say(owner, spouse, "promise.start.chests", 4600);
            Systems.Tidy.TidyModule.Order(new Systems.Tidy.TidyOrder { Who = spouse.Name, Farmer = owner.UniqueMultiplayerID, Way = Systems.Tidy.TidyWay.Asked });
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ the fire
    private void LightFires(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, HomeEvening evening, ulong gameTick)
    {
        evening.Fires.RemoveAll(each => each.isOn.Value || !house.furniture.Contains(each));
        if (evening.Fires.Count == 0)
        {
            Go(evening, evening.IsAlone ? HomeEvening.Act.Free : HomeEvening.Act.ToKitchen);
            return;
        }
        Furniture fire = evening.Fires[0];
        if (!ReachFire(spouse, state, house, fire, gameTick, out bool isThere))
        {
            if (isThere)
                evening.Fires.RemoveAt(0);
            return;
        }
        fire.isOn.Value = true;
        fire.initializeLightSource(fire.TileLocation);
        fire.setFireplace(true, true);
        evening.Lit.Add(fire);
        evening.Fires.RemoveAt(0);
        Say(owner, spouse, "evening.fire", many: 2);
        state.NextActionTick = gameTick + 110;
    }

    private void PutOutFires(NPC spouse, SpouseHomeState state, FarmHouse house, HomeEvening evening, ulong gameTick)
    {
        evening.Lit.RemoveAll(each => !each.isOn.Value || !house.furniture.Contains(each));
        if (evening.Lit.Count == 0)
        {
            Go(evening, HomeEvening.Act.Over);
            return;
        }
        Furniture fire = evening.Lit[0];
        if (!ReachFire(spouse, state, house, fire, gameTick, out bool isThere))
        {
            if (isThere)
                evening.Lit.RemoveAt(0);
            return;
        }
        fire.isOn.Value = false;
        fire.setFireplace(true, true);
        evening.Lit.RemoveAt(0);
        state.NextActionTick = gameTick + 60;
    }

    /// <param name="cannot">There is no way to get there, so it is better to leave it.</param>
    private bool ReachFire(NPC spouse, SpouseHomeState state, FarmHouse house, Furniture fire, ulong gameTick, out bool cannot)
    {
        cannot = false;
        Rectangle box = fire.GetBoundingBox();
        Point front = FindBestWalkableIndoorStandTile(house, new Point(box.Center.X / 64, box.Bottom / 64), 2);
        if (front == Point.Zero)
        {
            cannot = true;
            return false;
        }
        switch (WalkPhysicallyTo(spouse, house, front, state, gameTick, 0.9f))
        {
            case WalkResult.Arrived:
                spouse.Halt();
                spouse.controller = null;
                spouse.faceDirection(0);
                return true;
            case WalkResult.Unreachable:
                cannot = true;
                return false;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------ dinner
    private Point StoveOf(FarmHouse house, NPC spouse)
    {
        Point stove = house.getKitchenStandingSpot();
        if (stove == Point.Zero)
            stove = new Point(7, 5);
        return FindBestWalkableIndoorStandTile(house, stove, 3);
    }

    private void CookSupper(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, HomeEvening evening, ulong gameTick)
    {
        Point stove = StoveOf(house, spouse);
        if (evening.Now == HomeEvening.Act.ToKitchen)
        {
            switch (WalkPhysicallyTo(spouse, house, stove, state, gameTick, 0.9f))
            {
                case WalkResult.Walking:
                    return;
                case WalkResult.Unreachable:
                    Go(evening, HomeEvening.Act.Free);
                    return;
            }
            spouse.Halt();
            spouse.controller = null;
            spouse.faceDirection(0);
            (string dish, evening.Crop) = SupperDishes.Choose(spouse, state.PickedToday);
            evening.Supper = new Supper(SupperStage.Cooking, dish, Vector2.Zero, 0, 0, owner.UniqueMultiplayerID, false, EveningPlan.None);
            Supper.Put(spouse, evening.Supper);
            Go(evening, HomeEvening.Act.Cooking);
            evening.Until = gameTick + 960;
            evening.NextSign = gameTick + 40;
            bool hasTable = house.furniture.Any(static each => each.furniture_type.Value is Furniture.table or Furniture.longTable);
            Say(owner, spouse, evening.Crop != null ? "evening.cook.harvest" : hasTable ? "evening.cook" : "evening.cook.fridge", 4600, NameOf(dish), NameOf(evening.Crop), many: evening.Crop == null && hasTable ? 3 : 1);
            return;
        }

        spouse.controller = null;
        spouse.faceDirection(0);
        if (gameTick >= evening.NextSign)
        {
            evening.NextSign = gameTick + 170;
            bool isFirst = evening.Calls++ == 0;
            ToolAnimationService.PlayCookingSteamEffect(house, stove, broadcast: isFirst);
            if (!isFirst)
            {
                spouse.shake(260);
                house.localSound("furnace", stove.ToVector2(), null, StardewValley.Audio.SoundContext.Default);
            }
        }
        if (gameTick < evening.Until)
            return;
        evening.Calls = 0;
        if (!LayTable(owner, spouse, house, evening))
        {
            // without a table there is no dinner for two: the plate goes to the fridge
            Item? plate = ItemRegistry.Create(evening.Supper!.Dish, 1, 0, allowNull: true);
            if (plate != null && house.GetFridge() is { } fridge)
            {
                if (fridge.addItem(plate) is { } left)
                    Game1.createItemDebris(left, spouse.getStandingPosition(), 2, house);
                else
                    Say(owner, spouse, "evening.notable", 6000, NameOf(evening.Supper.Dish));
            }
            evening.Supper = evening.Supper with { Stage = SupperStage.Eaten, AreTheirsEaten = true, Wish = EveningPlans.WishOf(spouse) };
            Supper.Put(spouse, evening.Supper);
            Rest(state, evening);
            state.NextActionTick = gameTick + 400;
            return;
        }
        evening.Supper = evening.Supper! with { Stage = SupperStage.Carried };
        Supper.Put(spouse, evening.Supper);
        Go(evening, HomeEvening.Act.ToTable);
    }

    /// <summary>
    /// Chooses the table and the place of each one: a chair is left for the farmer, whoever cooked takes another if there is one,
    /// and if there is not they eat standing at the other side.
    /// </summary>
    private bool LayTable(Farmer owner, NPC spouse, FarmHouse house, HomeEvening evening)
    {
        List<Vector2> chairs = house.furniture.Where(static each => each.furniture_type.Value is Furniture.chair or Furniture.bench or Furniture.armchair or Furniture.couch)
            .SelectMany(static each => each.GetSeatPositions(true)).ToList();
        Furniture? best = null;
        float most = float.MinValue;
        Point stove = StoveOf(house, spouse);
        foreach (Furniture each in house.furniture)
        {
            if (each.furniture_type.Value is not (Furniture.table or Furniture.longTable))
                continue;
            Rectangle box = each.GetBoundingBox();
            int near = chairs.Count(seat => IsBeside(box, seat));
            float worth = Math.Min(2, near) * 12f + Math.Min(3, box.Width / 64) * 4f - (each.Name.Contains("End Table", StringComparison.OrdinalIgnoreCase) ? 14f : 0f)
                - Vector2.Distance(box.Center.ToVector2() / 64f, stove.ToVector2()) * 0.35f;
            if (worth > most && StandBeside(house, box, spouse) != Point.Zero)
                (most, best) = (worth, each);
        }
        if (best == null)
            return false;

        Rectangle table = best.GetBoundingBox();
        // the closest chair, but not one that shows only their back
        List<Vector2> here = chairs.Where(seat => IsBeside(table, seat)).OrderBy(seat => seat.Y * 64f + 32f > table.Bottom)
            .ThenBy(seat => Vector2.DistanceSquared(seat, spouse.Tile)).ToList();
        evening.Table = best;
        evening.Seat = here.Count >= 2 ? here[0] : null;
        evening.OnlySeat = here.Count == 1 ? here[0] : null;
        evening.Stand = StandBeside(house, table, spouse, evening.Seat, here.Count == 1 ? here[0] : null);
        Vector2 theirs = evening.Seat ?? evening.Stand.ToVector2();
        float aside = Math.Min(table.Width / 2f - 30f, 58f), side = (theirs.X * 64f + 32f - table.Center.X) switch { > 20f => 1f, < -20f => -1f, _ => 0f };
        if (side == 0f)
        {
            // both at the same side of the middle: the farmer gets the side of their own chair
            Vector2? own = here.FirstOrDefault(seat => seat != evening.Seat) is var other && other != default ? other : null;
            side = own is { } mine && mine.X * 64f + 32f < table.Center.X ? 1f : -1f;
        }
        aside = Math.Max(aside, 22f);
        evening.Supper = evening.Supper! with { Table = best.TileLocation, Theirs = (int)(aside * side), Yours = (int)(-aside * side) };
        return true;
    }

    private static bool IsBeside(Rectangle table, Vector2 seat)
    {
        Rectangle wide = table;
        wide.Inflate(72, 72);
        return wide.Contains((int)(seat.X * 64f) + 32, (int)(seat.Y * 64f) + 32);
    }

    /// <summary>A free tile next to a table: by their chair if they have one, and far from the chair of the farmer.</summary>
    private static Point StandBeside(FarmHouse house, Rectangle table, NPC spouse, Vector2? seat = null, Vector2? keepAway = null)
    {
        Point best = Point.Zero;
        float least = float.MaxValue;
        for (int x = table.Left / 64 - 1; x <= (table.Right - 1) / 64 + 1; x++)
        {
            for (int y = table.Top / 64 - 1; y <= (table.Bottom - 1) / 64 + 1; y++)
            {
                var tile = new Point(x, y);
                if (table.Contains(x * 64 + 32, y * 64 + 32) || !IsBedPerimeterTileWalkable(house, tile, spouse))
                    continue;
                bool isCorner = (x * 64 + 32 < table.Left || x * 64 + 32 > table.Right) && (y * 64 + 32 < table.Top || y * 64 + 32 > table.Bottom);
                float far = seat is { } chair ? Vector2.Distance(chair, tile.ToVector2()) * 3f : isCorner ? 6f : y * 64 + 32 > table.Bottom ? 3f : 0f;
                if (keepAway is { } other)
                    far -= Vector2.Distance(other, tile.ToVector2()) * 1.5f;
                far += Vector2.Distance(spouse.Tile, tile.ToVector2()) * 0.2f;
                if (far < least)
                    (least, best) = (far, tile);
            }
        }
        return best;
    }

    private void TakeSupperToTable(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, HomeEvening evening, ulong gameTick)
    {
        WalkResult step = WalkPhysicallyTo(spouse, house, evening.Stand, state, gameTick, 0.6f);
        if (step == WalkResult.Walking)
            return;
        if (step == WalkResult.Unreachable && Vector2.Distance(spouse.Tile, evening.Stand.ToVector2()) > 3f || evening.Table == null || !house.furniture.Contains(evening.Table))
        {
            Supper.Put(spouse, null);
            Go(evening, HomeEvening.Act.Free);
            return;
        }
        spouse.Halt();
        spouse.controller = null;
        spouse.faceGeneralDirection(evening.Table.GetBoundingBox().Center.ToVector2());
        house.playSound("woodyStep");
        evening.Supper = evening.Supper! with { Stage = SupperStage.Served };
        Supper.Put(spouse, evening.Supper);
        evening.ServedAt = Game1.timeOfDay;
        evening.Calls = 0;
        Go(evening, HomeEvening.Act.Waiting);
        evening.NextSign = gameTick + 50;
        CallToddlers(house, evening);
        if (evening.Seat is { } seat)
        {
            evening.IsSeated = true;
            SlideTo(spouse, state, seat * 64f);
        }
    }

    /// <summary>The little ones come running to the table.</summary>
    private static void CallToddlers(FarmHouse house, HomeEvening evening)
    {
        Rectangle table = evening.Table!.GetBoundingBox();
        foreach (Child child in house.characters.OfType<Child>())
        {
            if (child.Age != 3 || child.isSleeping.Value || Game1.timeOfDay >= 1900)
                continue;
            Point spot = StandBeside(house, table, child, null, evening.Stand.ToVector2());
            if (spot == Point.Zero)
                continue;
            child.Halt();
            child.controller = new StardewValley.Pathfinding.PathFindController(child, house, spot, -1);
            child.doEmote(20);
        }
    }

    private void WaitAtTable(Farmer owner, NPC spouse, SpouseHomeState state, HomeEvening evening, ulong gameTick)
    {
        HoldAtTable(spouse, evening);
        if (Game1.timeOfDay >= Math.Max(KeptAt, AdvanceGameTime(evening.ServedAt, 40)))
        {
            // it was getting cold: they eat, and the other plate waits under its cover
            bool hadWaited = evening.WaitsUp;
            evening.WaitsUp = hadWaited || WaitsUp(owner, spouse, evening);
            evening.Supper = evening.Supper! with { Stage = evening.WaitsUp && !hadWaited ? SupperStage.Waited : SupperStage.Kept, AreTheirsEaten = true };
            Supper.Put(spouse, evening.Supper);
            if (!evening.WaitsUp)
                Say(owner, spouse, "evening.alone", 4600);
            if (evening.Supper.Stage == SupperStage.Waited)
                Go(evening, HomeEvening.Act.Dozing);
            else if (hadWaited && Game1.timeOfDay >= EmbersAt)
                OffToBed(spouse, state, evening);
            else
                Go(evening, HomeEvening.Act.Dishes);
            return;
        }
        if (gameTick < evening.NextSign || evening.Calls >= 3)
            return;
        evening.NextSign = gameTick + 1500;
        evening.Calls++;
        Say(owner, spouse, evening.Calls == 1 ? "evening.ready" : "evening.ready.again", 4600, NameOf(evening.Supper!.Dish), many: evening.Calls == 1 ? 1 : 2);
    }

    /// <summary>Some nights they would rather wait at the table: the first time that dinner gets cold, and then now and again.</summary>
    private static bool WaitsUp(Farmer owner, NPC spouse, HomeEvening evening)
    {
        // from behind nobody would see that their eyes are closed
        if (evening.Table == null || (evening.IsSeated ? evening.Seat : evening.OnlySeat) is not { } chair || chair.Y * 64f + 32f > evening.Table.GetBoundingBox().Bottom
            || ReferenceEquals(owner.currentLocation, spouse.currentLocation))
            return false;
        int today = Game1.Date.TotalDays;
        bool isFirst = !spouse.modData.TryGetValue(WaitedKey, out string? raw) || !int.TryParse(raw, out int last);
        if (!isFirst && (today - int.Parse(raw!) < 3 || Utility.CreateDaySaveRandom(spouse.Name.Length * 31, 2040).NextDouble() > 0.4))
            return false;
        spouse.modData[WaitedKey] = today.ToString();
        if (!evening.IsSeated)
        {
            evening.Seat = chair;
            evening.IsSeated = true;
            HoldAtTable(spouse, evening);
        }
        return true;
    }

    /// <summary>
    /// On their chair, next to the covered plate, and before ten they are already asleep. The steps of whoever comes home wake them up,
    /// and dinner is served hot again.
    /// </summary>
    private static void DozeAtTable(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, HomeEvening evening, ulong gameTick)
    {
        spouse.controller = null;
        if (evening.IsSeated && evening.Seat is { } seat && Vector2.DistanceSquared(spouse.Position, seat * 64f) > 1f)
            spouse.Position = seat * 64f;
        if (evening.Until > 0)
        {
            if (gameTick < evening.Until)
                return;
            Say(owner, spouse, evening.WasAsleep ? "evening.dozed" : "evening.waited", 6400, many: 2);
            Go(evening, HomeEvening.Act.Waiting);
            return;
        }
        bool isAsleep = EveningModule.IsAsleepAtTable(spouse), isHere = ReferenceEquals(owner.currentLocation, house);
        evening.SeenAt = !isHere ? 0 : evening.SeenAt == 0 ? gameTick : evening.SeenAt;
        if (isHere && (Vector2.Distance(owner.Tile, spouse.Tile) < 5.5f || gameTick >= evening.SeenAt + 600))
        {
            evening.WasAsleep = isAsleep;
            evening.Until = gameTick + (isAsleep ? 55ul : 30ul);
            evening.Supper = evening.Supper! with { Stage = SupperStage.Served };
            Supper.Put(spouse, evening.Supper);
            evening.ServedAt = Game1.timeOfDay;
            evening.Calls = 4;
            HoldAtTable(spouse, evening);
            spouse.IsEmoting = false;
            spouse.doEmote(isAsleep ? 16 : 20);
            // the only chair is for whoever has not had dinner
            if (evening.OnlySeat != null)
                LeaveSeat(spouse, state, evening);
        }
        else if (isAsleep && gameTick >= evening.NextSign)
        {
            evening.NextSign = gameTick + 420;
            if (house.farmers.Any())
                spouse.doEmote(24);
        }
    }

    /// <summary>It is very late: the dishes can wait until tomorrow.</summary>
    private static void OffToBed(NPC spouse, SpouseHomeState state, HomeEvening evening)
    {
        if (evening.IsSeated)
            LeaveSeat(spouse, state, evening);
        Go(evening, evening.Lit.Count > 0 ? HomeEvening.Act.Embers : HomeEvening.Act.Over);
    }

    /// <summary>Whoever slept at the table all night could not put out the fire they had lit.</summary>
    private static void PutOutAfter(HomeEvening? evening)
    {
        if (evening is not { WaitsUp: true } || !Context.IsWorldReady)
            return;
        foreach (Furniture fire in evening.Lit.Where(static each => each.isOn.Value))
        {
            fire.isOn.Value = false;
            fire.setFireplace(false, true);
        }
    }

    private static void HoldAtTable(NPC spouse, HomeEvening evening)
    {
        spouse.Halt();
        spouse.controller = null;
        if (evening.IsSeated && evening.Seat is { } seat && Vector2.DistanceSquared(spouse.Position, seat * 64f) > 1f)
            spouse.Position = seat * 64f;
        if (evening.Table is { } table)
            spouse.faceGeneralDirection(table.GetBoundingBox().Center.ToVector2());
    }

    /// <summary>A farmer has sat down to their dinner, on whichever computer.</summary>
    internal void SitDownToSupper(string who, long farmer)
    {
        if (!_spouseHomeStates.TryGetValue(who, out SpouseHomeState? state) || state.Evening is not { Supper: { } supper } evening || supper.For != farmer || FindNpc(who) is not { } spouse)
            return;
        ulong now = ModEntry.CurrentTick;
        if (supper.Stage == SupperStage.Served)
        {
            evening.Supper = supper with { Stage = SupperStage.Eating };
            Supper.Put(spouse, evening.Supper);
            Go(evening, HomeEvening.Act.Supper);
            evening.Until = now + 320;
            state.NextActionTick = 0;
            return;
        }
        if (supper.Stage != SupperStage.Kept)
            return;
        // it had been waiting: the plate is taken away when it is empty, and they are glad if they are still up
        bool isAwake = !spouse.isSleeping.Value && Game1.timeOfDay < EmbersAt;
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || state.Evening is not { Supper: { Stage: SupperStage.Kept } late } same)
                return;
            same.Supper = late with { Stage = SupperStage.Eaten, Wish = isAwake ? EveningPlans.WishOf(spouse) : EveningPlan.None };
            Supper.Put(spouse, same.Supper);
            if (isAwake && Game1.GetPlayer(farmer) is { } back)
                Say(back, spouse, "evening.late", 4200);
        }, 5600);
    }

    /// <summary>The two of them have something to do now, so nobody gets up.</summary>
    internal void SpendTheEvening(string who, long farmer)
    {
        if (!_spouseHomeStates.TryGetValue(who, out SpouseHomeState? state) || state.OwnerFarmerId != farmer || state.Evening is not { } evening)
            return;
        if (evening.Supper is { Stage: SupperStage.Eaten } supper && FindNpc(who) is { } spouse)
        {
            evening.Supper = supper with { Wish = EveningPlan.None };
            Supper.Put(spouse, evening.Supper);
        }
        if (evening.Now is HomeEvening.Act.Dishes && evening.IsSeated && FindNpc(who) is { } seated)
            LeaveSeat(seated, state, evening);
        Go(evening, HomeEvening.Act.Together);
        evening.Until = ModEntry.CurrentTick + 420;
    }

    private static void LeaveSeat(NPC spouse, SpouseHomeState state, HomeEvening evening)
    {
        evening.IsSeated = false;
        if (evening.Stand != Point.Zero)
            SlideTo(spouse, state, evening.Stand.ToVector2() * 64f);
    }

    private void WashDishes(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, HomeEvening evening, ulong gameTick)
    {
        if (evening.IsSeated)
        {
            LeaveSeat(spouse, state, evening);
            return;
        }
        Point sink = StoveOf(house, spouse);
        if (evening.Until == 0)
        {
            WalkResult step = WalkPhysicallyTo(spouse, house, sink, state, gameTick, 0.9f);
            if (step == WalkResult.Walking)
                return;
            if (step == WalkResult.Unreachable)
            {
                Rest(state, evening);
                return;
            }
            spouse.Halt();
            spouse.controller = null;
            spouse.faceDirection(0);
            evening.Until = gameTick + 420;
            evening.NextSign = gameTick;
        }
        if (gameTick >= evening.NextSign)
        {
            evening.NextSign = gameTick + 140;
            ToolAnimationService.PlayDishwashingBubbles(house, sink);
        }
        if (gameTick >= evening.Until)
            Rest(state, evening);
    }

    /// <summary>Nothing else to do: to the fire, the television or the pet, as always.</summary>
    private static void Rest(SpouseHomeState state, HomeEvening evening)
    {
        Go(evening, HomeEvening.Act.Free);
        state.IndoorBlockIndex = 3;
        state.IndoorStage = IndoorBlockStage.WalkingToSpot;
        state.CurrentNavTarget = null;
    }

    /// <summary>At the table everybody tells something that is true.</summary>
    private static void TellTheDay(Farmer owner, NPC spouse, SpouseHomeState state)
    {
        (string key, int many) = state switch
        {
            { Kept: not Promise.None } => ("evening.day.promise", 0),
            { WateredCount: > 8 } => ("evening.day.watered", state.WateredCount),
            { HarvestedCount: > 4 } => ("evening.day.harvested", state.HarvestedCount),
            { PettedCount: > 2 } => ("evening.day.petted", state.PettedCount),
            { HasCompletedTownOutingToday: true } => ("evening.day.town", 0),
            _ => (Game1.isRaining ? "evening.day.rain" : "evening.day.quiet", 0)
        };
        if (!ReferenceEquals(owner.currentLocation, spouse.currentLocation))
            return;
        var tokens = new { playerName = EveningModule.NameFor(spouse, owner), npcName = spouse.displayName, count = many };
        // a kept promise goes first; then, what the little ones say about last night's story
        string? tale = state.Kept == Promise.None && spouse.currentLocation is FarmHouse house ? BedtimeModule.AtDinner(house, owner) : null;
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, tale ?? I18n.Get(key, tokens), 5400);
    }
}
