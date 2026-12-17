using ST.SharedKernel.Features.IAM.Users.Dtos;
using FluentValidation;

namespace ST.SharedKernel.Validation.Features.IAM.Users.Validators;

public sealed class ValidatePasswordResetLinkRequestValidator : AbstractValidator<ValidatePasswordResetLinkRequest>
{
    public ValidatePasswordResetLinkRequestValidator()
    {
        RuleFor(request => request.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(request => request.Token).NotEmpty().MaximumLength(4096);
    }
}
