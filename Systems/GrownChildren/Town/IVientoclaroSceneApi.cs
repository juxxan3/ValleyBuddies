namespace ValleyBuddies.Systems.GrownChildren.Town;

/// <summary>
/// The newest part of the town's API: the child who travels appears in person in the town's arrival scene, and the farms
/// that took the child in get a brick on the town's Wall of Friends.
/// It is asked for apart from <see cref="IVientoclaroTownApi"/>, so an older copy of the town that lacks it keeps working.
/// </summary>
public interface IVientoclaroSceneApi
{
    /// <summary>The internal name of the child's character. It has to be repeated every morning.</summary>
    void SetPatronNpc(string npcName);

    /// <summary>One line per farm, as "farm|farmer|1" (1 = a real farm of another player, 0 = a made-up one). Every morning.</summary>
    void SetFriendFarms(string[] farms);
}
