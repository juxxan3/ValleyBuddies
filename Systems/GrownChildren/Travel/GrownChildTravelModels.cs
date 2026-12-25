using System;
using System.Collections.Generic;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>v9.5.0 One stack of plain goods inside a travel backpack (base-game objects only, no hidden data).</summary>
public sealed class TravelGood
{
    public string Id { get; set; } = string.Empty; // unqualified (O) id
    public int Count { get; set; }
    public int Quality { get; set; }
    /// <summary>Hand-made pieces only: the design code and the signature. Empty for ordinary goods.</summary>
    public string Code { get; set; } = string.Empty;
    public string Maker { get; set; } = string.Empty;
    public string Farm { get; set; } = string.Empty;
    /// <summary>Hand-made pieces only: the price the maker wrote on the tag. 0 = the usual price of the trade.</summary>
    public int Ask { get; set; }
}

/// <summary>v9.5.0 A trip of the player's own child, from the packed backpack to the letter with the news.</summary>
public sealed class TravelTrip
{
    public string TripId { get; set; } = string.Empty; // 32 hex characters, never reused
    public string ChildNpcId { get; set; } = string.Empty;
    public int DepartTotalDay { get; set; } // first day away
    public int ReturnTotalDay { get; set; } // first day back at home
    public List<TravelGood> Goods { get; set; } = new();
    public int Letter { get; set; } = 1;
    /// <summary>v10.0.0 A few handwritten lines under the letter (already cleaned and checked). Empty = none.</summary>
    public string Note { get; set; } = string.Empty;
    public bool AllToChild { get; set; }
    public bool Online { get; set; }
    public bool Uploaded { get; set; }
    public bool DepartureAnnounced { get; set; }
    public bool ReturnAnnounced { get; set; }
}

/// <summary>v9.5.0 Somebody else's child staying at this farm (arrival day + the next morning).</summary>
public sealed class TravelGuestVisit
{
    public string TripId { get; set; } = string.Empty;
    public string ChildName { get; set; } = string.Empty;
    public string Farmer { get; set; } = string.Empty;
    public string Farm { get; set; } = string.Empty;
    public int Letter { get; set; } = 1;
    /// <summary>v10.0.0 The other farmer's handwritten lines, checked again on this computer. Empty = none.</summary>
    public string Note { get; set; } = string.Empty;
    public List<TravelGood> Goods { get; set; } = new();
    public List<int> Sold { get; set; } = new();
    public int Reply { get; set; }
    /// <summary>A small present of the host for the parent who sent the child.</summary>
    public TravelGood? Gift { get; set; }
    public GrownChildAppearance Look { get; set; } = new();
    public int ArrivalTotalDay { get; set; }
    public bool Announced { get; set; }
    public bool Greeted { get; set; }
    /// <summary>The letter from the other farm was opened. Another dialogue can cut in between greeting and letter.</summary>
    public bool LetterRead { get; set; }
    public bool Thanked { get; set; }
    /// <summary>Local test visit: nothing is reported to the server.</summary>
    public bool IsTest { get; set; }
}

/// <summary>v9.5.0 Result of a finished visit, waiting to be sent after the save that contains it.</summary>
public sealed class TravelGuestReport
{
    public string TripId { get; set; } = string.Empty;
    public List<int> Sold { get; set; } = new();
    public int Reply { get; set; }
    public TravelGood? Gift { get; set; }
}

/// <summary>v9.5.0 Per-save travel state. Written only while the game saves, so goods and money can never disagree with it.</summary>
/// <summary>One stamp in a child's passport: a farm that hosted the child, or a merchant crown.</summary>
public sealed class TravelStamp
{
    public string ChildNpcId { get; set; } = string.Empty;
    public string Farm { get; set; } = string.Empty;
    public string Farmer { get; set; } = string.Empty;
    public int TotalDay { get; set; }
    public int Gold { get; set; }
    public int Kinds { get; set; }
    /// <summary>A real farm of another player (double ring), not a made-up one.</summary>
    public bool Real { get; set; }
    public bool Crown { get; set; }
}

/// <summary>A child who once stayed at this farm: on other Sundays they may keep a stall at the Travellers' Fair.</summary>
public sealed class TravelFairFriend
{
    public string ChildName { get; set; } = string.Empty;
    public string Farmer { get; set; } = string.Empty;
    public string Farm { get; set; } = string.Empty;
    public GrownChildAppearance Look { get; set; } = new();
}

public sealed class TravelSaveState
{
    /// <summary>Visitors remembered for the Travellers' Fair, oldest first. Capped.</summary>
    public List<TravelFairFriend> FairFriends { get; set; } = new();
    /// <summary>Stamps of every child, oldest first. Capped: the oldest ones fall out.</summary>
    public List<TravelStamp> Passport { get; set; } = new();
    /// <summary>A child came back without selling anything: until this day a kind word from the parent is welcome.</summary>
    public Dictionary<string, int> SadUntilTotalDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Children who were comforted: their next made-up trip cannot go wrong and their crafts find buyers more easily.</summary>
    public List<string> Cheered { get; set; } = new();
    public List<TravelTrip> Trips { get; set; } = new();
    public TravelGuestVisit? Guest { get; set; }
    public List<TravelGuestReport> PendingReports { get; set; } = new();
    public List<string> PendingAcks { get; set; } = new();
    public List<string> PendingCancels { get; set; } = new();
    public List<TravelGood> ReturnedGoods { get; set; } = new();
    public Dictionary<string, int> RestUntilTotalDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int LastGuestTotalDay { get; set; } = -100;
    public int TripsCompleted { get; set; }
    /// <summary>Times a child of this farm was crowned best merchant of a three-day race.</summary>
    public int MerchantCrowns { get; set; }
    /// <summary>Last letter chosen (0 = none yet), last split and last backpack: offered again as a shortcut.</summary>
    public int LastLetter { get; set; }
    public bool LastAllToChild { get; set; }
    public List<TravelGood> LastGoods { get; set; } = new();
    /// <summary>Clues about the ruined town brought home so far (0 to 5). The fifth one is the finding.</summary>
    public int CluesFound { get; set; }
}

/// <summary>v9.5.0 Per-computer consent. Off until the player reads the explanation and says yes.</summary>
public sealed class TravelConsent
{
    public bool OnlineEnabled { get; set; }
    public bool ReceiveGuests { get; set; } = true;
    /// <summary>v10.0.0 Show the handwritten lines other farmers add to their letters. Off = only the ready-made letter.</summary>
    public bool ShowNotes { get; set; } = true;
    public string SecretToken { get; set; } = string.Empty;
}
