namespace ValleyBuddies.Systems.GrownChildren.Town;

/// <summary>
/// What the town past the hills lets other mods ask of it. The town is optional: when it is not installed this is never resolved.
/// The caller charges the money on its side; the town only changes itself.
/// </summary>
public interface IVientoclaroTownApi
{
    /// <summary>Somebody has already found the town.</summary>
    bool Known { get; }

    /// <summary>The town already has an owner.</summary>
    bool Bought { get; }

    int TownPrice { get; }

    /// <summary>Tells the town who is paying and how much they have saved. Not stored: repeat it every morning.</summary>
    void SetPatron(string childName, int savings);

    bool BuyTown();

    /// <summary>The work that comes next, or empty when none is open.</summary>
    string NextWork();

    int WorkPrice(string work);

    string WorkName(string work);

    /// <summary>The work is a house: neighbours come with it.</summary>
    bool BringsNeighbours(string work);

    bool FundWork(string work);
}
