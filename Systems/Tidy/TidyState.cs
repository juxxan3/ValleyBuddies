using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.AgencyCore;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>Why somebody has set about tidying up.</summary>
internal enum TidyWay
{
    /// <summary>The farmer said yes.</summary>
    Asked,
    /// <summary>The farmer asked for it to be done whenever it is needed.</summary>
    Always,
    /// <summary>The farmer has left everything any which way and is off in a hurry.</summary>
    Hurry,
    /// <summary>Last night it was left half done.</summary>
    GoOn
}

/// <summary>What has been agreed. It is written on the computer of whoever asks, and carried out on the one of the host.</summary>
internal sealed class TidyOrder
{
    public string Who { get; set; } = string.Empty;
    public long Farmer { get; set; }
    public TidyWay Way { get; set; }
    /// <summary>The places to tidy up, by their name; none to go wherever it is needed.</summary>
    public List<string> Places { get; set; } = new();
    /// <summary>What has been paid for it.</summary>
    public int Price { get; set; }
    /// <summary>It is about what the farmer has thrown on the ground.</summary>
    public bool IsGround { get; set; }
    /// <summary>The farmer has already heard it from another room.</summary>
    public bool IsTold { get; set; }
}

/// <summary>What somebody who tidies up remembers from one step to the next.</summary>
internal sealed class TidyState : FarmWorkerStateBase
{
    internal const string Going = "going", Looking = "looking", Working = "working", Leaving = "leaving";

    internal TidyOrder Order = new();
    internal bool HasBegun, IsOver, IsPutDown;

    /// <summary>The farmer has told them to leave it.</summary>
    internal bool IsCalledOff;

    /// <summary>The places still to be done, and what is being done in the one of now.</summary>
    internal readonly List<GameLocation> Places = new();
    internal TidyWork? Work;

    /// <summary>Where they were when they were asked, to go back there.</summary>
    internal GameLocation? Home;

    // the next stop and what is being done there
    internal TidyWork.Stop? Stop;
    internal Point Stand;
    internal bool IsOpen, IsLost;

    /// <summary>There were chests that they could not get to: something is in the way.</summary>
    public bool IsBlocked { get; set; }
    internal ulong Until;
    internal int Waits, Walked;

    // what they look at before starting, and what they have to say
    internal readonly List<int> ToLook = new();
    internal List<string> Remarks = new();
    internal ulong QuietUntil;
    internal int Said;
    internal bool HasGreeted, HasTold, HasAskedToWait;

    /// <summary>The last time of the clock at which something was done with nobody watching.</summary>
    internal int Clock = -1;

    // what has been done in the places that are finished
    internal int Moved, Joined, PickedUp, Arranged;

    /// <summary>How many things they thought they would move, counting the ones already moved.</summary>
    internal int Expected;
}
