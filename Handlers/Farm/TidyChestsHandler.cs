namespace ValleyBuddies.Handlers.Farm;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Tidy;
using ValleyBuddies.Utilities;

/// <summary>
/// Somebody puts the chests of a farm in order as a person would: they look inside a few, say what they are going to do, and
/// then carry everything by hand, no more at once than what fits in their bag. If nobody is around it goes on just the same,
/// a couple of chests every ten minutes of the clock.
/// </summary>
public sealed class TidyChestsHandler : INpcJobHandler
{
    private const int Look = 15;                                    // ticks between steps
    private const int LidTicks = 20, HandTicks = 13, ArrangeTicks = 26, ThinkTicks = 70;
    private const int WaitForLid = 40;                              // times a chest that somebody has open is looked at again
    private const int StopsWhileAway = 2, Bedtime = 2200, WalksAtMost = 160, LidsAtMost = 3, RemarksAtMost = 3;
    private const int TriesAtOnce = 2, StandsAtOnce = 3;            // a way is not looked for more often than this in one step
    private const float Close = 0.6f, StretchedArm = 3.2f, Earshot = 12f;   // tiles

    public JobKind Kind => JobKind.TidyChests;

    public void Tick(JobExecutionContext ctx)
    {
        TidyState state = ctx.Job.GetOrCreateState<TidyState>();
        NPC who = ctx.Npc;
        if (who.currentLocation == null || state.IsOver)
            return;
        if (!state.HasBegun)
        {
            Begin(ctx, state);
            return;
        }
        // on a farm of one, the world stands still while a page is open
        if (!Game1.shouldTimePass())
        {
            state.Until = Math.Max(state.Until, ctx.GameTick + 4);
            return;
        }
        if (ctx.GameTick < state.Until)
            return;
        if (state.Phase != TidyState.Leaving && (state.IsCalledOff || Game1.timeOfDay >= Bedtime))
        {
            LeaveIt(ctx, state, state.IsCalledOff ? "tidy.stopped" : "tidy.late");
            return;
        }
        if (state.Phase == TidyState.Leaving)
            TickLeaving(ctx, state);
        else if (who.currentLocation.farmers.Count == 0 && !IsComingIn(state))
            TickAway(ctx, state);
        else if (state.Phase == TidyState.Going)
            TickGoing(ctx, state);
        else if (state.Phase == TidyState.Looking)
            TickLooking(ctx, state);
        else
            TickWorking(ctx, state);
    }

    public void OnAbort(JobExecutionContext ctx)
    {
        if (!ctx.Job.TryGetState(out TidyState? state))
            return;
        TidyModule.PutDown(ctx.Npc, state, isUnfinished: state.Phase != TidyState.Leaving);
        TidyModule.Forget(ctx.Npc);
    }

    /// <summary>Whose chests they are, also when that farmer has gone to sleep to another house or has left the farm.</summary>
    private static Farmer OwnerOf(JobExecutionContext ctx, TidyState state) => Game1.GetPlayer(state.Order.Farmer) ?? ctx.Owner ?? Game1.player;

    private static void Say(NPC who, string words, int ms = 4200) => ModEntry.ConversationBridge.ShowCompanionBubble(who, words, ms);

    private static bool IsWith(NPC who, Farmer farmer) => ReferenceEquals(farmer.currentLocation, who.currentLocation) && Vector2.Distance(farmer.Tile, who.Tile) < Earshot;

    // ------------------------------------------------------------------ starting
    private static void Begin(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        state.HasBegun = true;
        state.Order = ctx.Job.Data.TryGetValue(TidyModule.OrderKey, out object? order) && order is TidyOrder agreed ? agreed : new TidyOrder { Who = who.Name, Farmer = ctx.Job.FarmerId };
        TidyModule.Watch(who, ctx.Job, state);
        who.Sprite.CurrentAnimation = null;
        who.Sprite.StopAnimation();
        ctx.Navigator.StopCleanly(who);

        Farmer farmer = OwnerOf(ctx, state);
        List<GameLocation> all = TidyPlaces.Of(farmer);
        state.Home = all.Contains(who.currentLocation) ? who.currentLocation : null;
        // when the farmer asks for it, a little disorder is reason enough
        float patience = state.Order.Way switch { TidyWay.Asked => TidyTalk.AskedWhenMess, TidyWay.GoOn => 0.5f, _ => 1f };
        foreach (GameLocation place in all)
        {
            if (state.Order.Places.Count == 0 ? TidyModule.PlanFor(place, farmer, patience) != null : state.Order.Places.Contains(place.NameOrUniqueName))
                state.Places.Add(place);
        }
        // first where they already are, and then where the farmer is
        Bring(state.Places, farmer.currentLocation);
        Bring(state.Places, who.currentLocation);
        NextPlace(ctx, state);

        static void Bring(List<GameLocation> places, GameLocation? first)
        {
            if (first != null && places.Remove(first))
                places.Insert(0, first);
        }
    }

    /// <summary>Goes on with the next place, or ends when there are none left.</summary>
    private static void NextPlace(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        Farmer farmer = OwnerOf(ctx, state);
        if (state.Work is { } done)
        {
            done.LetGo();
            done.Plan.Remember();
            state.Moved += done.Moved;
            state.Joined += done.Joined;
            state.PickedUp += done.PickedUp;
            state.Arranged += done.Arranged;
            state.IsBlocked |= done.OutOfReach.Count > 0;
            state.Work = null;
        }
        while (state.Places.Count > 0)
        {
            GameLocation place = state.Places[0];
            state.Places.RemoveAt(0);
            List<Item> lying = TidyModule.ThingsOnGround(place);
            GameLocation? chests = TidyPlan.HasChests(place) ? place : lying.Count > 0 ? TidyModule.NearestChests(place, farmer) : null;
            if (chests == null)
                continue;
            TidyPlan plan = TidyPlan.Of(chests, lying);
            state.Work = new TidyWork(plan, TidyModule.HandsOf(who, farmer), place);
            state.Stop = null;
            state.IsOpen = false;
            state.Waits = 0;
            state.Phase = TidyState.Going;
            state.Remarks = TidyWords.Remarks(plan, who);
            state.Expected = state.Moved + lying.Count + (state.Work.IsOnlyBringing ? 0 : plan.Mess().Moves);
            ChooseWhatToLookAt(who, state);
            Show(who, state);
            return;
        }
        Finish(ctx, state);
    }

    /// <summary>What everybody can see: what is in the crate, and how far along they are.</summary>
    private static void Show(NPC who, TidyState state)
    {
        if (state.Work is { } work)
            TidyShow.SetHands(who, work.Hands, state.Moved + work.Moved, Math.Max(work.Hands.Count, state.Expected - state.Moved - work.Moved));
    }

    /// <summary>Before touching anything they lift a few lids: the worst ones, and fewer if they know the chests or are in a hurry.</summary>
    private static void ChooseWhatToLookAt(NPC who, TidyState state)
    {
        state.ToLook.Clear();
        if (state.HasTold || state.Work!.IsOnlyBringing)
            return;
        TidyPlan plan = state.Work.Plan;
        bool isHere = ReferenceEquals(who.currentLocation, plan.Place);
        var worst = new List<(int Spot, float Mess)>();
        for (int i = 0; i < plan.Spots.Count; i++)
        {
            int mess = plan.OutOfPlace(i).Count + TidySorter.Scattered(plan.Spots[i].Slots);
            if (mess > 0)
                worst.Add((i, mess - (isHere ? Vector2.Distance(who.Tile, plan.Spots[i].Tile) * 0.4f : 0f)));
        }
        worst.Sort(static (a, b) => a.Mess != b.Mess ? b.Mess.CompareTo(a.Mess) : a.Spot.CompareTo(b.Spot));
        int many = state.Order.Way == TidyWay.Asked ? LidsAtMost : 1;
        for (int i = 0; i < worst.Count && i < many; i++)
            state.ToLook.Add(worst[i].Spot);
    }

    // ------------------------------------------------------------------ on the way
    private static void TickGoing(JobExecutionContext ctx, TidyState state)
    {
        TidyWork work = state.Work!;
        GameLocation first = work.HasMoreOutside(ctx.Npc.Tile) ? work.Ground : work.Place;
        if (!GoTo(ctx, state, first))
            return;
        Greet(ctx, state);
        state.Phase = state.ToLook.Count > 0 && ReferenceEquals(first, work.Place) ? TidyState.Looking : TidyState.Working;
        state.Walked = 0;
    }

    /// <summary>What they say when they arrive, if they have come on their own.</summary>
    private static void Greet(JobExecutionContext ctx, TidyState state)
    {
        if (state.HasGreeted)
            return;
        state.HasGreeted = true;
        NPC who = ctx.Npc;
        Farmer farmer = OwnerOf(ctx, state);
        string? words = state.Order.Way switch
        {
            TidyWay.Hurry when !state.Order.IsTold => TidyTalk.CalmDown(who, farmer, state.Order.IsGround),
            TidyWay.Always => I18n.Get("tidy.always"),
            TidyWay.GoOn => I18n.Get("tidy.goon"),
            _ => null
        };
        if (words == null)
            return;
        if (IsWith(who, farmer))
        {
            who.faceTowardFarmerForPeriod(2600, 12, false, farmer);
            state.Until = ctx.GameTick + 130;
        }
        Say(who, words, 4600);
        state.QuietUntil = ctx.GameTick + 330;
    }

    /// <summary>Whether they are on their way to a place where somebody is waiting for them.</summary>
    private static bool IsComingIn(TidyState state) => state.Phase == TidyState.Going && state.Work is { } work && (work.Place.farmers.Count > 0 || work.Ground.farmers.Count > 0);

    /// <summary>Takes them through the doors to another place. True once they are there.</summary>
    private static bool GoTo(JobExecutionContext ctx, TidyState state, GameLocation target)
    {
        NPC who = ctx.Npc;
        GameLocation here = who.currentLocation;
        if (ReferenceEquals(here, target))
            return true;
        Farmer farmer = OwnerOf(ctx, state);
        if (!TidyPlaces.IsTheirs(here, farmer))
        {
            // from any other part of the valley they appear at the door of the house
            Farm farm = Game1.getFarm();
            Point porch = ctx.Navigator.GetOwnerHomeExteriorDoorTile(farm, farmer), below = new(porch.X, porch.Y + 1);
            Enter(ctx, state, farm, ctx.Navigator.GetAdjacentWalkableTile(farm, below, below, who));
            return ReferenceEquals(farm, target);
        }
        if (TidyPlaces.Way(who, here, target, farmer) is not { } way)
            return true;
        if (here.farmers.Count > 0 && !Walk(ctx, state, here, way.Door, 1.6f) && !state.IsLost)
            return false;
        state.IsLost = false;
        Enter(ctx, state, way.Next, way.Inside);
        return ReferenceEquals(who.currentLocation, target);
    }

    private static void Enter(JobExecutionContext ctx, TidyState state, GameLocation place, Point tile)
    {
        NPC who = ctx.Npc;
        GameLocation before = who.currentLocation;
        if (before.farmers.Count > 0)
            before.playSound("doorClose", who.Tile);
        ctx.Navigator.LogWarpAudit("TidyChests_Door", who, place, tile);
        NpcActionExecutor.SafeWarpNpc(who, place, tile.ToVector2());
        ctx.Navigator.StopCleanly(who);
        FarmTaskHelper.ResetTaskStuckState(state, who);
        state.Walked = 0;
        if (place.farmers.Count > 0)
            place.playSound("doorClose", tile.ToVector2());
        state.Until = ctx.GameTick + 12;
    }

    /// <summary>One more step towards a tile. True once they are there; <see cref="TidyState.IsLost"/> tells that there is no way.</summary>
    private static bool Walk(JobExecutionContext ctx, TidyState state, GameLocation place, Point to, float near = Close)
    {
        NPC who = ctx.Npc;
        Vector2 target = to.ToVector2();
        float far = Vector2.Distance(who.Tile, target);
        if (far <= near)
        {
            FarmTaskHelper.ResetTaskStuckState(state, who);
            ctx.Navigator.StopCleanly(who);
            state.Walked = 0;
            return true;
        }
        if (ctx.GameTick % Look != 0)
            return false;
        if (++state.Walked > WalksAtMost || FarmTaskHelper.TryMonitorAndRescueStuckWorker(ctx, state, place, target, rescueThreshold: 150))
        {
            state.Walked = 0;
            state.IsLost = true;
            return false;
        }
        FarmTaskHelper.NavigateAlongRouteOrDirect(ctx, state, place, target);
        who.speed = far > 8f ? 3 : 2;                               // with a long way ahead, a little faster
        who.addedSpeed = 0;
        return false;
    }

    // ------------------------------------------------------------------ looking
    private static void TickLooking(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        TidyWork work = state.Work!;
        if (!ReferenceEquals(who.currentLocation, work.Place))
        {
            state.Stop = null;
            state.Phase = TidyState.Going;
            return;
        }
        if (state.IsOpen)
        {
            CloseLid(who, state, work.Place);
            state.ToLook.RemoveAt(0);
            state.Stop = null;
            state.Until = ctx.GameTick + 10;
            return;
        }
        if (state.ToLook.Count == 0)
        {
            Tell(ctx, state);
            state.Phase = TidyState.Working;
            return;
        }
        int spot = state.ToLook[0];
        TidyPlan.Spot at = work.Plan.Spots[spot];
        if (state.Stop is not { } stop || stop.Spot != spot)
        {
            if (at.IsBusy || !at.IsThere(work.Place) || !FindStand(ctx, state, work.Place, at.Tile))
            {
                state.ToLook.RemoveAt(0);
                return;
            }
            state.Stop = new TidyWork.Stop(spot, at.Tile, false);
        }
        if (!Walk(ctx, state, work.Place, state.Stand))
        {
            if (state.IsLost)
            {
                state.IsLost = false;
                state.ToLook.RemoveAt(0);
                state.Stop = null;
            }
            return;
        }
        OpenLid(who, state, at, work.Place);
        who.doEmote(at.Filled == 0 ? 32 : 8);
        state.Until = ctx.GameTick + ThinkTicks;
    }

    /// <summary>They have seen enough: they turn around and explain what they are going to do.</summary>
    private static void Tell(JobExecutionContext ctx, TidyState state)
    {
        state.HasTold = true;
        NPC who = ctx.Npc;
        Farmer farmer = OwnerOf(ctx, state);
        if (IsWith(who, farmer))
            who.faceTowardFarmerForPeriod(2400, 12, false, farmer);
        Say(who, TidyWords.Plan(state.Work!.Plan, state.Work.Most, TidyModule.ThingsOnGround(state.Work.Ground).Count), 6400);
        state.QuietUntil = ctx.GameTick + 540;
        state.Until = ctx.GameTick + 120;
    }

    // ------------------------------------------------------------------ carrying
    private static void TickWorking(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        TidyWork work = state.Work!;
        if (!ReferenceEquals(who.currentLocation, work.Place) && !ReferenceEquals(who.currentLocation, work.Ground))
        {
            state.Stop = null;                                      // something has taken them out of here
            state.IsOpen = false;
            state.Phase = TidyState.Going;
            return;
        }
        if (state.Stop is not { } stop)
        {
            if (Choose(ctx, state) is not { } next)
                return;
            state.Stop = stop = next;
        }
        GameLocation place = who.currentLocation;
        if (!state.IsOpen && !Walk(ctx, state, place, state.Stand))
        {
            if (!state.IsLost)
                return;
            state.IsLost = false;
            if (Vector2.Distance(who.Tile, stop.Tile) > StretchedArm)
            {
                Avoid(work, stop);
                state.Stop = null;
                return;
            }
        }
        if (stop.IsGround)
            PickUp(ctx, state, work, stop);
        else
            HandsIn(ctx, state, work, stop);
    }

    /// <summary>The next stop, with a place to stand in front of it. Null while there is none yet, or when this place is finished.</summary>
    private static TidyWork.Stop? Choose(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        TidyWork work = state.Work!;
        GameLocation here = who.currentLocation;
        bool isOutside = work.IsOnlyBringing && ReferenceEquals(here, work.Ground), isWaiting = false;
        for (int tries = 0; ; tries++)
        {
            if ((isOutside ? work.NextOnGround(who.Tile) : work.Next(who.Tile, out isWaiting)) is not { } stop)
                break;
            if (FindStand(ctx, state, here, stop.Tile))
                return stop;
            Avoid(work, stop);
            if (tries + 1 >= TriesAtOnce)
            {
                state.Until = ctx.GameTick + 3;                     // the rest, in the next step
                return null;
            }
        }
        if (isWaiting && ++state.Waits < WaitForLid)
        {
            if (!state.HasAskedToWait)
            {
                state.HasAskedToWait = true;
                Say(who, I18n.Get("tidy.wait"));
            }
            state.Until = ctx.GameTick + 45;
            return null;
        }
        // with the hands full, or nothing else to pick up: to the chests; and back, if something is still lying outside
        if (isOutside ? work.Hands.Count > 0 : work.HasMoreOutside(who.Tile))
            state.Phase = TidyState.Going;
        else
            NextPlace(ctx, state);
        return null;
    }

    private static void Avoid(TidyWork work, TidyWork.Stop stop)
    {
        if (stop.IsGround)
            work.Miss(stop.Tile);
        else
            work.OutOfReach.Add(stop.Spot);
    }

    private static void PickUp(JobExecutionContext ctx, TidyState state, TidyWork work, TidyWork.Stop stop)
    {
        NPC who = ctx.Npc;
        if (!work.PickUp(stop.Tile))
        {
            work.Miss(stop.Tile);                                   // there may be more on the next tile
            state.Stop = null;
            return;
        }
        who.faceGeneralDirection(stop.Tile * 64f + new Vector2(32f));
        TidyShow.Fly(who.currentLocation, who, stop.Tile, work.Last!, isTaken: true);
        Show(who, state);
        who.currentLocation.playSound("pickUpItem", who.Tile);
        state.Until = ctx.GameTick + HandTicks;
    }

    private static void HandsIn(JobExecutionContext ctx, TidyState state, TidyWork work, TidyWork.Stop stop)
    {
        NPC who = ctx.Npc;
        GameLocation place = work.Place;
        TidyPlan.Spot at = work.Plan.Spots[stop.Spot];
        if (at.IsBusy || !at.IsThere(place))
        {
            // a farmer has opened it in the meantime, or has taken it away
            CloseLid(who, state, place);
            state.Stop = null;
            state.Until = ctx.GameTick + 20;
            return;
        }
        if (!state.IsOpen)
        {
            OpenLid(who, state, at, place);
            state.Until = ctx.GameTick + LidTicks;
            return;
        }

        TidyWork.Did did = work.Move(stop.Spot);
        if (did != TidyWork.Did.Nothing)
        {
            bool isTaken = did == TidyWork.Did.Took;
            TidyShow.Fly(place, who, at.Tile, work.Last!, isTaken);
            Show(who, state);
            place.playSound(isTaken ? "pickUpItem" : "Ship", at.Tile);
            state.Until = ctx.GameTick + HandTicks;
            return;
        }
        if (work.ShouldArrange(stop))
        {
            work.Arrange(stop.Spot);
            at.Chest.shakeTimer = 320;
            place.playSound("shwip", at.Tile);
            state.Until = ctx.GameTick + ArrangeTicks;
            return;
        }
        CloseLid(who, state, place);
        state.Stop = null;
        state.Waits = 0;
        state.Until = ctx.GameTick + 8;
        Remark(ctx, state);
    }

    /// <summary>From time to time they say something about what they have just seen inside.</summary>
    private static void Remark(JobExecutionContext ctx, TidyState state)
    {
        if (state.Remarks.Count == 0 || ctx.GameTick < state.QuietUntil || state.Said >= RemarksAtMost)
            return;
        Say(ctx.Npc, state.Remarks[0], 5200);
        state.Remarks.RemoveAt(0);
        state.Said++;
        state.QuietUntil = ctx.GameTick + 960;
    }

    private static void OpenLid(NPC who, TidyState state, TidyPlan.Spot at, GameLocation place)
    {
        who.faceGeneralDirection(at.Tile * 64f + new Vector2(32f));
        state.IsOpen = true;
        TidyShow.SetLid(who, at.Tile);
        place.playSound("openChest", at.Tile);
    }

    private static void CloseLid(NPC who, TidyState state, GameLocation place)
    {
        if (!state.IsOpen)
            return;
        state.IsOpen = false;
        TidyShow.SetLid(who, null);
        place.playSound("doorCreakReverse", who.Tile);
    }

    /// <summary>
    /// Where to stand to have a chest at hand: in front of it if that is possible, then at its sides, and only then behind it
    /// or at a corner. It has to be somewhere they can walk to.
    /// </summary>
    private static bool FindStand(JobExecutionContext ctx, TidyState state, GameLocation place, Vector2 target)
    {
        NPC who = ctx.Npc;
        Point at = target.ToPoint(), from = who.TilePoint;
        var tiles = new List<(Point Tile, float Cost)>();
        for (int x = -2; x <= 2; x++)
        {
            for (int y = -2; y <= 2; y++)
            {
                var tile = new Point(at.X + x, at.Y + y);
                if (!NpcActionExecutor.IsTileWalkable(place, tile, who))
                    continue;
                int ring = Math.Max(Math.Abs(x), Math.Abs(y));
                float side = ring == 2 ? 14f : x != 0 && y != 0 ? 6f : y > 0 ? 0f : y == 0 ? 1.5f : 3f;
                tiles.Add((tile, side + Vector2.Distance(from.ToVector2(), tile.ToVector2()) * 0.6f));
            }
        }
        tiles.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        for (int i = 0; i < tiles.Count && i < StandsAtOnce; i++)
        {
            Point tile = tiles[i].Tile;
            if (tile == from)
            {
                state.Stand = tile;
                return true;
            }
            if (ctx.Navigator.FindCompleteRoute(place, from, tile, who, maxExpansions: 9000) is not { Count: > 0 } route)
                continue;
            state.Stand = tile;
            state.ActiveRoute = route;
            state.ActiveRouteGoal = tile.ToVector2();
            state.ActiveRouteIndex = route.Count > 22 ? 17 : route.Count - 1;
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ while nobody is watching
    /// <summary>With nobody there nothing is walked or drawn: every ten minutes of the clock a couple of chests are done.</summary>
    private static void TickAway(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        if (state.Clock == Game1.timeOfDay || state.Work is not { } work)
            return;
        state.Clock = Game1.timeOfDay;
        ctx.Navigator.StopCleanly(who);
        CloseLid(who, state, who.currentLocation);
        state.Stop = null;
        state.HasTold = state.HasGreeted = true;
        state.ToLook.Clear();
        for (int i = 0; i < StopsWhileAway; i++)
        {
            bool isWaiting = false;
            if ((work.HasMoreOutside(who.Tile) ? work.NextOnGround(who.Tile) : work.Next(who.Tile, out isWaiting)) is not { } stop)
            {
                if (!isWaiting || ++state.Waits > 6)
                    NextPlace(ctx, state);
                return;
            }
            GameLocation place = stop.IsGround ? work.Ground : work.Place;
            if (place.farmers.Count > 0)
            {
                state.Phase = TidyState.Going;                      // where there is somebody, everything is done on foot
                return;
            }
            Point at = stop.Tile.ToPoint(), stand = ctx.Navigator.GetAdjacentWalkableTile(place, at, new Point(at.X, at.Y + 1), who);
            if (!ReferenceEquals(who.currentLocation, place))
                NpcActionExecutor.SafeWarpNpc(who, place, stand.ToVector2());
            else
                who.setTilePosition(stand);
            state.Phase = TidyState.Working;
            if (stop.IsGround)
            {
                while (work.PickUp(stop.Tile))
                {
                }
                work.Miss(stop.Tile);
                continue;
            }
            for (int hand = 0; hand < 80 && work.Move(stop.Spot) != TidyWork.Did.Nothing; hand++)
            {
            }
            if (work.ShouldArrange(stop))
                work.Arrange(stop.Spot);
        }
        Show(who, state);
    }

    // ------------------------------------------------------------------ ending
    /// <summary>It is late, or the farmer has changed their mind: what is in the hands goes back into a chest, and that is all.</summary>
    private static void LeaveIt(JobExecutionContext ctx, TidyState state, string key)
    {
        CloseLid(ctx.Npc, state, ctx.Npc.currentLocation);
        TidyModule.PutDown(ctx.Npc, state, isUnfinished: true);
        Say(ctx.Npc, I18n.Get(key), 4600);
        state.Phase = TidyState.Leaving;
        state.Until = ctx.GameTick + 90;
    }

    private static void Finish(JobExecutionContext ctx, TidyState state)
    {
        NPC who = ctx.Npc;
        Farmer farmer = OwnerOf(ctx, state);
        TidyModule.PutDown(who, state, isUnfinished: false);
        int done = state.Moved + state.Joined;
        bool isForNothing = done + state.Arranged == 0, isPaid = state.Order.Price > 0;
        if (isForNothing)
            TidyModule.GiveBack(state.Order);                       // nobody pays for nothing
        string words = isForNothing && state.IsBlocked ? I18n.Get(isPaid ? "tidy.done.blocked.refund" : "tidy.done.blocked")
            : isForNothing ? I18n.Get(isPaid ? "tidy.done.refund" : "tidy.done.already")
            : done == 0 ? I18n.Get("tidy.done.inside")
            : state.Moved < 2 ? I18n.Get("tidy.done.few")
            : state.Joined < 2 ? I18n.Get("tidy.done.moved", new { moved = state.Moved })
            : TidyWords.Any("tidy.done", 2, new { moved = state.Moved, joined = state.Joined });
        bool isHere = ReferenceEquals(farmer.currentLocation, who.currentLocation);
        if (isHere)
        {
            if (IsWith(who, farmer))
                who.faceTowardFarmerForPeriod(3000, 12, false, farmer);
            who.doEmote(32);
        }
        else if (done + state.Arranged > 0)
        {
            ModEntry.MultiplayerSync?.SendPrivateNotice(farmer.UniqueMultiplayerID, I18n.Get("tidy.done.notice", new { npcName = who.displayName }), isError: false, hudType: HUDMessage.newQuest_type);
        }
        Say(who, words, 5600);
        if (done > 0)
            ctx.RecordMemory(who.Name, $"I tidied up the farmer's chests: I moved {state.Moved} things to the chest where they belong and joined {state.Joined} repeated stacks.");
        ModEntry.ModMonitor?.Log($"[Tidy] {who.Name} is done: {state.Moved} moved, {state.Joined} joined, {state.PickedUp} picked up, {state.Arranged} chests arranged.", StardewModdingAPI.LogLevel.Trace);
        state.Phase = TidyState.Leaving;
        state.Until = ctx.GameTick + (isHere ? 150ul : 0ul);
    }

    /// <summary>Whoever walks with a farmer goes back to them on their own; somebody of the house goes back to where they were.</summary>
    private static void TickLeaving(JobExecutionContext ctx, TidyState state)
    {
        if (ctx.Companion == null && state.Home is { } home)
        {
            // with nobody around, all the doors in one go
            for (int doors = 0; doors < 3 && !GoTo(ctx, state, home); doors++)
            {
                if (ctx.Npc.currentLocation.farmers.Count > 0)
                    return;
            }
        }
        state.IsOver = true;
        ctx.Job.Done = true;
        TidyModule.Forget(ctx.Npc);
    }
}
