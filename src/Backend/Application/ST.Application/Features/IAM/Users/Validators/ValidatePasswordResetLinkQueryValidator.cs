using ST.Application.Features.IAM.Users.Queries;
using ST.SharedKernel.Validation.Features.IAM.Users.Validators;
using FluentValidation;

namespace ST.Application.Features.IAM.Users.Validators;

public sealed class ValidatePasswordResetLinkQueryValidator : AbstractValidator<ValidatePasswordResetLinkQuery>
{
    public ValidatePasswordResetLinkQueryValidator()
    {
        RuleFor(query => query.Request)
            .NotNull()
            .SetValidator(new ValidatePasswordResetLinkRequestValidator());
    }
}
