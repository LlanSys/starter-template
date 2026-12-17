namespace ST.Application.Features.IAM.Users.Contracts.Interfaces;

/// <summary>
/// Names other modules may show for the actor ids they recorded (audit, history, "changed by"). It needs no user-administration
/// permission, returns names only, and only for the current workspace.
/// </summary>
public interface IAccountDisplayNames
{
    /// <summary>The label shown for an id that is unknown or belongs to another workspace.</summary>
    public const string UnknownUser = "Unknown user";

    /// <summary>The label shown for platform support staff who acted in this workspace through a support grant.</summary>
    public const string PlatformSupport = "Platform support";

    /// <summary>
    /// Returns an entry for every requested id. Accounts of the workspace, deleted ones included, keep their name; the system
    /// actor shows as itself; platform support staff show as <see cref="PlatformSupport"/> and never by name; any other id
    /// gets <see cref="UnknownUser"/>, never the id.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> FindAsync(IEnumerable<string> actorIds, CancellationToken cancellationToken);
}
