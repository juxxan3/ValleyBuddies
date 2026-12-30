using System;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Execution;

/// <summary>The night at home: going to bed on foot, and not leaving it until morning.</summary>
public sealed partial class NpcActionExecutor
{
    private const float SlideStep = 2.5f;

    /// <summary>
    /// Whoever sleeps stays where they are, whatever they had in the basket: it waits in the fridge, and they say so in their sleep.
    /// Whoever fell asleep on their feet wakes up, and goes to bed like everybody else.
    /// </summary>
    private void TickSpouseAsleep(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick)
    {
        if (spouse.currentLocation is not FarmHouse home || gameTick < _dayStartedTick + 50 || Systems.TogetherModule.Holds(spouse.Name))
            return;

        bool isInBed = IsNpcInsideBedFootprint(spouse, home, out _) || state.AsleepAt is { } spot && Vector2.DistanceSquared(spouse.Position, spot) < 64f * 64f;
        if (Game1.timeOfDay < 2200 || !isInBed)
        {
            WakeAndExtractNpcFromBed(spouse, home, null, owner);
            return;
        }

        // every half an hour the game takes them to their side of the bed, asleep or not
        if (spouse.controller != null || spouse.temporaryController != null)
        {
            spouse.controller = null;
            spouse.temporaryController = null;
            spouse.Halt();
        }
        state.AsleepAt ??= spouse.Position;

        // once in a long while they get up without waking, and afterwards they go back to bed
        if (gameTick % 600 == 0 && owner.currentLocation == home && Systems.Mishaps.MishapModule.WalksAsleep(owner, spouse))
        {
            state.AsleepAt = null;
            state.Phase = SpouseHomePhase.GoingToBed;
            state.BedEdge = null;
            state.NextActionTick = 0;
            return;
        }
        if (Vector2.DistanceSquared(spouse.Position, state.AsleepAt.Value) > 1f)
            spouse.Position = state.AsleepAt.Value;

        if (state.HasPendingHarvestForOwner && state.HarvestBasket.Count > 0)
            LeaveBasketInFridge(owner, spouse, state);

        if (state.IsBasketInFridge && gameTick % 30 == 0 && owner.currentLocation == home && Vector2.Distance(owner.Tile, spouse.Tile) <= 9f)
        {
            state.IsBasketInFridge = false;
            string murmur = I18n.Get($"spouse.home.sleep_basket.v{Game1.random.Next(1, 3)}", new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName });
            ModEntry.ConversationBridge.ShowCompanionBubble(spouse, murmur, 4500);
        }
        else if (gameTick % 240 == 0 && !spouse.IsEmoting)
        {
            spouse.doEmote(24);
        }
    }

    /// <summary>The last steps to bed, on foot like the others, and under the covers.</summary>
    private void LieDown(Farmer owner, NPC spouse, SpouseHomeState state, BedFurniture bed, Point spot)
    {
        Vector2 pillow = spot.ToVector2() * 64f;
        if (spouse.currentLocation.farmers.Count > 0 && Vector2.DistanceSquared(spouse.Position, pillow) > 24f * 24f)
        {
            SlideTo(spouse, state, pillow);
            return;
        }

        if (state.HarvestBasket.Count > 0)
            LeaveBasketInFridge(owner, spouse, state);
        EnterSleepingInBed(spouse, null, bed, spot);
        state.BedEdge = null;
        state.AsleepAt = spouse.Position;
        ModEntry.ModMonitor?.Log($"[SpouseHome] {spouse.Name} went to sleep at {spot}", LogLevel.Debug);
    }

    /// <summary>What was for the player waits in the fridge. What does not fit there is put away at the end of the day, as always.</summary>
    private static void LeaveBasketInFridge(Farmer owner, NPC spouse, SpouseHomeState state)
    {
        state.HasPendingHarvestForOwner = false;
        state.IsDeliveringPendingHarvest = false;
        if ((GetOwnerHouse(owner) ?? Game1.getLocationFromName("FarmHouse") as FarmHouse)?.GetFridge() is not { } fridge)
            return;

        int before = state.HarvestBasket.Sum(static each => each.Stack);
        foreach (Item item in state.HarvestBasket.ToList())
        {
            if (fridge.addItem(item) == null)
                state.HarvestBasket.Remove(item);
        }
        int left = state.HarvestBasket.Sum(static each => each.Stack);
        state.IsBasketInFridge |= left < before;
        ModEntry.ModMonitor?.Log($"[SpouseHome] {spouse.Name} left {before - left} item(s) in the fridge for {owner.Name} before going to sleep ({left} did not fit).", LogLevel.Debug);
    }

    /// <summary>Takes them to a spot close by on foot, over whatever is in the way: nobody ever sees them jump.</summary>
    private static void SlideTo(NPC npc, SpouseHomeState state, Vector2 spot)
    {
        npc.Halt();
        npc.controller = null;
        npc.temporaryController = null;
        state.CurrentNavTarget = null;
        state.BedSlideOutTargetTile = new Point((int)(spot.X / 64f), (int)(spot.Y / 64f));
        state.BedSlideOutTargetPixel = spot;
        state.BedSlideOutTicksRemaining = SlideTime(npc.Position, spot);
    }

    /// <summary>The same last steps to bed for whoever stays the night. True once they are on their pillow.</summary>
    private static bool ReachPillow(NPC npc, CompanionState comp, Point spot)
    {
        Vector2 pillow = spot.ToVector2() * 64f;
        if (npc.currentLocation?.farmers.Count is null or 0 || Vector2.DistanceSquared(npc.Position, pillow) <= 24f * 24f)
            return true;
        npc.Halt();
        npc.controller = null;
        npc.temporaryController = null;
        comp.BedSlideOutTargetTile = spot;
        comp.BedSlideOutTargetPixel = pillow;
        comp.BedSlideOutTicksRemaining = SlideTime(npc.Position, pillow);
        return false;
    }

    private static int SlideTime(Vector2 from, Vector2 to) => (int)(Vector2.Distance(from, to) / SlideStep) + 12;

    /// <summary>
    /// Nobody stays on the doormat, in everybody's way: two steps in. Only there: the row above the door is floor like any other,
    /// and being taken to the door from the far end of it looked like magic.
    /// </summary>
    private static bool StepOffTheDoormat(NPC npc, SpouseHomeState state, FarmHouse house)
    {
        Point entry = house.getEntryLocation(), at = npc.TilePoint;
        if (Math.Abs(at.X - entry.X) > 1 || at.Y < entry.Y - 1 || at.Y == entry.Y - 1 && npc.controller != null)
            return false;
        var inside = new Point(entry.X, Math.Max(4, entry.Y - 2));
        if (!IsBedPerimeterTileWalkable(house, inside, npc))
            return false;
        SlideTo(npc, state, inside.ToVector2() * 64f);
        return true;
    }
}
