using ST.Persistence.Common;
using ST.Persistence.Features.IAM.DataContext;
using ST.Application.Features.IAM.Users.Queries;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.QueryHandlers;

/// <summary>
/// Staff directory reads. Users are tenant-filtered by the IAM context; only active people (<see cref="ActiveHumanAccount.Person"/>) are returned,
/// projected to identifier, name and email.
/// </summary>
internal sealed class StaffDirectoryHandler(UserManager<AppUser> userManager, IamDBContext context, TimeProvider clock)
    : IRequestHandler<SearchStaffDirectoryQuery, AppResponse<IReadOnlyList<DirectoryUserResponse>>>,
        IRequestHandler<ResolveStaffDirectoryQuery, AppResponse<IReadOnlyList<DirectoryUserResponse>>>
{
    public async Task<AppResponse<IReadOnlyList<DirectoryUserResponse>>> Handle(
        SearchStaffDirectoryQuery request,
        CancellationToken cancellationToken)
    {
        var take = Math.Clamp(request.Take, 1, StaffDirectory.MaxSearchResults);
        var query = ActiveUsers();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = query.WhereAnyContains(context, request.Search,
                user => user.Email, user => user.UserName, user => user.FirstName + " " + user.LastName);
        }

        var users = await Project(query.OrderBy(user => user.FirstName).ThenBy(user => user.LastName).ThenBy(user => user.Id).Take(take))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return AppResponses.Success<IReadOnlyList<DirectoryUserResponse>>(users);
    }

    public async Task<AppResponse<IReadOnlyList<DirectoryUserResponse>>> Handle(
        ResolveStaffDirectoryQuery request,
        CancellationToken cancellationToken)
    {
        var ids = request.Ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
            .Take(ResolveDirectoryUsersRequest.MaxIds).ToList();

        if (ids.Count == 0)
        {
            return AppResponses.Success<IReadOnlyList<DirectoryUserResponse>>([]);
        }

        var users = await Project(ActiveUsers().Where(user => ids.Contains(user.Id))).ToListAsync(cancellationToken).ConfigureAwait(false);
        return AppResponses.Success<IReadOnlyList<DirectoryUserResponse>>(users);
    }

    private IQueryable<AppUser> ActiveUsers()
    {
        return ActiveHumanAccount.WherePerson(userManager.Users.AsNoTracking(), context, clock.GetUtcNow());
    }

    private static IQueryable<DirectoryUserResponse> Project(IQueryable<AppUser> query)
    {
        return query.Select(user => new DirectoryUserResponse(
            user.Id,
            (user.FirstName + " " + user.LastName).Trim() == string.Empty ? user.UserName! : (user.FirstName + " " + user.LastName).Trim(),
            user.Email,
            !user.EmailConfirmed));
    }
}
