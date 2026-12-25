namespace ValleyBuddies.Systems.GrownChildren.Town;

/// <summary>
/// The newer part of the town's API: the parent may leave gold at the town's notice board so the child can buy the town at once.
/// It is asked for apart from <see cref="IVientoclaroTownApi"/>, so an older copy of the town that lacks it keeps working.
/// </summary>
public interface IVientoclaroLoanApi
{
    /// <summary>Gold the parent lent at the notice board. It is handed over once: the caller adds it to the child's savings.</summary>
    int TakeLent();
}
