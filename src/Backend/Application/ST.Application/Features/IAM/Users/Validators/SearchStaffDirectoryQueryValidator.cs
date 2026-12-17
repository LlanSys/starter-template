using FluentValidation;
using ST.Application.Features.IAM.Users.Queries;

namespace ST.Application.Features.IAM.Users.Validators;

public sealed class SearchStaffDirectoryQueryValidator : AbstractValidator<SearchStaffDirectoryQuery>
{
    public SearchStaffDirectoryQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100);
    }
}
