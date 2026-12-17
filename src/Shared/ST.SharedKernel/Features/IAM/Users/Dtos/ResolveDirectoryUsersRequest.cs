namespace ST.SharedKernel.Features.IAM.Users.Dtos;

public sealed record ResolveDirectoryUsersRequest(IReadOnlyList<string> Ids)
{
    public const int MaxIds = 100;
}
