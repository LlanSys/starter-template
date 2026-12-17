using FluentValidation;
using ST.Application.Features.IAM.Users.Queries;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.Application.Features.IAM.Users.Validators;

public sealed class ResolveStaffDirectoryQueryValidator : AbstractValidator<ResolveStaffDirectoryQuery>
{
    public ResolveStaffDirectoryQueryValidator()
    {
        RuleFor(x => x.Ids).NotNull()
            .Must(ids => ids is null || ids.Count <= ResolveDirectoryUsersRequest.MaxIds)
            .WithMessage($"Resolve at most {ResolveDirectoryUsersRequest.MaxIds} users at a time.");

        RuleForEach(x => x.Ids).NotEmpty().MaximumLength(450);
    }
}
