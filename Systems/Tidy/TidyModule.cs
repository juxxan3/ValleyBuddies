using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// Who tidies up the chests, when, and for whom. Whatever is asked for on any computer of the farm is carried out on the one
/// of the host. It also keeps an eye on everybody who has something in their hands: whatever happens to them, at the end of
/// the day every single thing is in a chest again.
/// </summary>
internal static class TidyModule
{
    /// <summary>Where a job keeps what was agreed.</summary>
    internal const string OrderKey = "tidy";

    /// <summary>From when until when somebody sets about it without being asked right then.</summary>
    private const int FirstHour = 830, LastHour = 1700;
    private const int WatchEvery = 30, Pockets = 6, OnTheirOwnEachDay = 2;

    private sealed record Running(NPC Who, NpcJob Job, TidyState State);

    private static readonly Dictionary<string, Running> Works = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<long, int> OnTheirOwn = new();
    private static int _clock = -1;

    /// <summary>With Automate the machines take what they need from the chests that touch them, so those are left alone.</summary>
    internal static bool MachinesUseChests { get; private set; }

    internal static bool IsOn => TogetherOptions.Current.TidyChests;

    internal static void Initialize(IModHelper helper)
    {
        helper.Events.GameLoop.GameLaunched += (_, _) => MachinesUseChests = helper.ModRegistry.IsLoaded("Pathoschild.Automate");
        helper.Events.GameLoop.DayEnding += (_, _) => EndDay();
        TogetherPost.On<TidyOrder>("tidy.order", static (from, order) =>
        {
            order.Farmer = from;
            if (Context.IsMainPlayer)
                Start(order);
        });
        TogetherPost.On<string>("tidy.stop", static (from, who) =>
        {
            if (Context.IsMainPlayer)
                CallOff(who, from);
        });
        TogetherPost.On<int>("tidy.back", static (_, price) => Game1.player.Money += price);
    }

    // ------------------------------------------------------------------ the family
    /// <summary>Those who live with a farmer and could give them a hand: who they are married to, and their grown children.</summary>
    internal static List<NPC> FamilyOf(Farmer farmer)
    {
        var family = new List<NPC>();
        foreach (string name in NpcActionExecutor.GetAllSpousesAndRoommatesForFarmer(farmer))
            Add(name);
        foreach (GrownChildProfile child in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (child is { IsIndependent: false } && IsParent(child, farmer))
                Add(child.ChildNpcId);
        }
        return family;

        void Add(string name)
        {
            if (!string.IsNullOrEmpty(name) && NpcActionExecutor.FindNpc(name) is { } who && !family.Contains(who))
                family.Add(who);
        }
    }

    private static bool IsParent(GrownChildProfile child, Farmer farmer) =>
        child.OwnerFarmerId == farmer.UniqueMultiplayerID || farmer.team.GetSpouse(child.OwnerFarmerId) == farmer.UniqueMultiplayerID;

    internal static bool IsFamily(NPC who, Farmer farmer)
    {
        if (GrownChildRegistryService.Instance.TryGetProfile(who.Name, out GrownChildProfile? child) && child != null)
            return IsParent(child, farmer);
        return IsPartner(who, farmer);
    }

    internal static bool IsChild(NPC who) => GrownChildRegistryService.Instance.IsPlayerChildNpcName(who.Name);

    private static bool IsPartner(NPC who, Farmer farmer) => farmer.friendshipData.TryGetValue(who.Name, out Friendship? bond) && (bond.IsMarried() || bond.IsRoommate());

    /// <summary>Whether they are at home, awake, and with nothing else in hand.</summary>
    internal static bool IsFree(NPC who, Farmer farmer) =>
        who.currentLocation != null && !who.IsInvisible && !who.isSleeping.Value && !TidyShow.IsWorking(who) && !TogetherModule.Holds(who.Name)
        && !NpcActionExecutor.Instance.IsManagedCompanion(who.Name) && TidyPlaces.IsTheirs(who.currentLocation, farmer)
        && (!Context.IsMainPlayer || !IsChild(who) || GrownChildControlArbiter.GetActiveOwner(who.Name) <= ChildControlOwner.HouseholdRoutine);

    /// <summary>How many things somebody can carry at once: what fits in their bag, or one if it is full.</summary>
    internal static int HandsOf(NPC who, Farmer farmer) =>
        NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out _) ? Math.Max(1, Pockets - CompanionBackpackService.Instance.GetStoredItemCount(who.Name, farmer.UniqueMultiplayerID)) : Pockets;

    // ------------------------------------------------------------------ whether there is something to do
    /// <summary>What is lying on the ground of a place.</summary>
    internal static List<Item> ThingsOnGround(GameLocation place)
    {
        var things = new List<Item>();
        foreach (var (what, _) in TidyGround.In(place))
        {
            if (TidyGround.See(what) is { } thing)
                things.Add(thing);
        }
        return things;
    }

    /// <summary>For what is lying where there are no chests: the ones that somebody would take it to.</summary>
    internal static GameLocation? NearestChests(GameLocation place, Farmer farmer)
    {
        List<GameLocation> all = TidyPlaces.Of(farmer);
        if (place is not Farm && TidyPlan.HasChests(Game1.getFarm()))
            return Game1.getFarm();
        foreach (GameLocation other in all)
        {
            if (!ReferenceEquals(other, place) && other is not Cellar && other.IsActiveLocation() && TidyPlan.HasChests(other))
                return other;
        }
        return null;
    }

    /// <summary>What there is to do in a place, or null when it is not worth getting up for.</summary>
    /// <param name="patience">With more than one, only a real mess counts.</param>
    internal static TidyPlan? PlanFor(GameLocation place, Farmer farmer, float patience)
    {
        List<Item> lying = ThingsOnGround(place);
        if (TidyPlan.HasChests(place))
        {
            TidyPlan plan = TidyPlan.Of(place, lying);
            return lying.Count > 0 || plan.IsMessy(patience) ? plan : null;
        }
        return lying.Count > 0 && NearestChests(place, farmer) is { } chests ? TidyPlan.Of(chests, lying) : null;
    }

    /// <summary>The places of a farmer where there is something to tidy up, the worst one first: how much work it is, and how many things have to be carried.</summary>
    internal static List<(GameLocation Place, int Things, int Moves)> Messy(Farmer farmer, float patience = 1f)
    {
        var messy = new List<(GameLocation Place, int Things, int Moves)>();
        foreach (GameLocation place in TidyPlaces.Of(farmer))
        {
            if (!place.IsActiveLocation() || PlanFor(place, farmer, patience) is not { } plan)
                continue;
            var (moves, joins, scattered, _) = plan.Mess();
            int lying = ThingsOnGround(place).Count;
            if (!ReferenceEquals(plan.Place, place))
                moves = joins = scattered = 0;                      // only what is lying here is taken there
            messy.Add((place, Math.Max(1, moves + joins + scattered / 2 + lying), moves + lying));
        }
        messy.Sort(static (a, b) => b.Things.CompareTo(a.Things));
        return messy;
    }

    // ------------------------------------------------------------------ asking for it
    /// <summary>Something has been agreed: it is done at once, or the host is told.</summary>
    internal static void Order(TidyOrder order)
    {
        if (Context.IsMainPlayer)
            Start(order);
        else
            TogetherPost.Send("tidy.order", order, Game1.MasterPlayer.UniqueMultiplayerID);
    }

    /// <summary>The farmer does not want them to go on.</summary>
    internal static void Stop(NPC who)
    {
        if (Context.IsMainPlayer)
            CallOff(who.Name, Game1.player.UniqueMultiplayerID);
        else
            TogetherPost.Send("tidy.stop", who.Name, Game1.MasterPlayer.UniqueMultiplayerID);
    }

    private static void Start(TidyOrder order)
    {
        Farmer? farmer = Game1.GetPlayer(order.Farmer);
        NPC? who = NpcActionExecutor.FindNpc(order.Who);
        if (farmer == null || who?.currentLocation == null || !IsOn)
        {
            GiveBack(order);
            return;
        }
        NpcActionExecutor all = NpcActionExecutor.Instance;
        bool isWithSomebody = all.TryGetCompanionInfo(who.Name, out var with);
        if (Works.ContainsKey(who.Name) || (isWithSomebody ? with.FarmerId != 0 && with.FarmerId != order.Farmer : !IsFree(who, farmer)))
        {
            GiveBack(order);
            if (order.Way == TidyWay.Asked)
                ModEntry.MultiplayerSync?.SendPrivateNotice(order.Farmer, I18n.Get("tidy.busy", new { npcName = who.displayName }), isError: false, hudType: HUDMessage.newQuest_type);
            return;
        }

        if (order.Price > 0)
            TidyMarks.SetOwed(farmer, who.Name, true);
        TidyMarks.SetGoOn(farmer, null);
        var job = new NpcJob { NpcName = who.Name, Kind = JobKind.TidyChests, FarmerId = order.Farmer, FarmerName = farmer.Name, CreatedTick = unchecked((int)ModEntry.CurrentTick) };
        job.Data[OrderKey] = order;
        all.Enqueue(job);
        // the others only have to know it when they see them in the corner of the screen
        if (isWithSomebody && Context.IsMultiplayer)
            ModEntry.BroadcastJob(who.Name, JobKind.TidyChests, order.Farmer, farmer.Name);
        ModEntry.ModMonitor?.Log($"[Tidy] {who.Name} sets about the chests of {farmer.Name} ({order.Way}, {(order.Places.Count == 0 ? "everywhere" : string.Join(", ", order.Places))}).", LogLevel.Trace);
    }

    /// <summary>What was paid for nothing goes back to who paid it.</summary>
    internal static void GiveBack(TidyOrder order)
    {
        if (order.Price <= 0)
            return;
        if (order.Farmer == Game1.player.UniqueMultiplayerID)
            Game1.player.Money += order.Price;
        else
            TogetherPost.Send("tidy.back", order.Price, order.Farmer);
        order.Price = 0;
    }

    private static void CallOff(string who, long farmer)
    {
        if (Works.TryGetValue(who, out Running? work) && work.State.Order.Farmer == farmer)
            work.State.IsCalledOff = true;
    }

    // ------------------------------------------------------------------ looking after them
    /// <summary>Somebody has started: from now on, what they carry is looked after.</summary>
    internal static void Watch(NPC who, NpcJob job, TidyState state) => Works[who.Name] = new Running(who, job, state);

    /// <summary>Whether somebody of the family is tidying the chests of this farmer right now: not the moment for a prank.</summary>
    internal static bool IsBusyFor(Farmer farmer) => Works.Values.Any(work => work.State.Order.Farmer == farmer.UniqueMultiplayerID);

    internal static void Forget(NPC who) => Works.Remove(who.Name);

    /// <summary>
    /// They stop, whatever the reason. Nothing stays in their hands, what each chest is for is written down, and if there was
    /// still something to do it is known tomorrow.
    /// </summary>
    internal static void PutDown(NPC who, TidyState state, bool isUnfinished)
    {
        TidyShow.Clear(who);
        if (state.IsPutDown)
            return;
        state.IsPutDown = true;
        if (state.Work is { } work)
        {
            work.LetGo();
            work.Plan.Remember();
            state.Moved += work.Moved;
            state.Joined += work.Joined;
            state.PickedUp += work.PickedUp;
            state.Arranged += work.Arranged;
            state.Work = null;
        }
        state.Places.Clear();
        state.ToLook.Clear();
        if (Game1.GetPlayer(state.Order.Farmer) is not { } farmer)
            return;
        TidyMarks.SetOwed(farmer, who.Name, isUnfinished && (state.Order.Price > 0 || TidyMarks.IsOwed(farmer, who.Name)));
        if (isUnfinished && !state.IsCalledOff && IsFamily(who, farmer))
            TidyMarks.SetGoOn(farmer, who.Name);
    }

    /// <summary>On the computer of the host, once in each step of the game.</summary>
    internal static void Tick(uint ticks)
    {
        if (!Context.IsMainPlayer || ticks % WatchEvery != 0)
            return;
        if (Works.Count > 0)
        {
            foreach (Running work in new List<Running>(Works.Values))
            {
                if (NpcActionExecutor.Instance.IsDoing(work.Job))
                {
                    work.State.IsCalledOff |= !IsOn;
                    continue;
                }
                // something has taken them away from this without a word
                PutDown(work.Who, work.State, isUnfinished: true);
                Works.Remove(work.Who.Name);
            }
        }
        if (_clock == Game1.timeOfDay)
            return;
        _clock = Game1.timeOfDay;
        if (IsOn && _clock is >= FirstHour and <= LastHour && !Game1.eventUp && !Utility.isFestivalDay())
        {
            foreach (Farmer farmer in Game1.getOnlineFarmers())
                SendSomebody(farmer);
        }
    }

    /// <summary>Whoever was told to do it whenever it is needed, or could not finish last night, gets to it.</summary>
    private static void SendSomebody(Farmer farmer)
    {
        foreach (Running work in Works.Values)
        {
            if (work.State.Order.Farmer == farmer.UniqueMultiplayerID)
                return;
        }
        string? late = TidyMarks.GoOn(farmer);
        int done = OnTheirOwn.GetValueOrDefault(farmer.UniqueMultiplayerID);
        if (late == null && done >= OnTheirOwnEachDay)
            return;
        foreach (NPC who in FamilyOf(farmer))
        {
            TidyMarks.Answer answer = TidyMarks.AnswerTo(farmer, who.Name);
            bool goesOn = late == who.Name && answer != TidyMarks.Answer.Never;
            if (!goesOn && (answer != TidyMarks.Answer.Always || done >= OnTheirOwnEachDay) || !IsFree(who, farmer))
                continue;
            if (Messy(farmer, goesOn ? 0.5f : 1f).Count == 0)
            {
                TidyMarks.SetGoOn(farmer, null);
                return;
            }
            OnTheirOwn[farmer.UniqueMultiplayerID] = done + 1;
            Start(new TidyOrder { Who = who.Name, Farmer = farmer.UniqueMultiplayerID, Way = goesOn ? TidyWay.GoOn : TidyWay.Always });
            return;
        }
    }

    /// <summary>Before the game is saved, nobody has anything in their hands.</summary>
    private static void EndDay()
    {
        TidyTalk.Forget();
        OnTheirOwn.Clear();
        _clock = -1;
        if (!Context.IsMainPlayer)
            return;
        foreach (Running work in Works.Values)
            PutDown(work.Who, work.State, isUnfinished: work.State.Phase != TidyState.Leaving);
        Works.Clear();
        Utility.ForEachCharacter(static who =>
        {
            if (TidyShow.IsWorking(who))
                TidyShow.Clear(who);
            return true;
        });
    }

    internal static void Forget()
    {
        Works.Clear();
        OnTheirOwn.Clear();
        _clock = -1;
        TidyTalk.Forget();
        TidyShow.Forget();
    }
}
