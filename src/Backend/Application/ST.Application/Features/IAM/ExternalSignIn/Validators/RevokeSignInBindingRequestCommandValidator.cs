using FluentValidation;
using ST.Application.Features.IAM.ExternalSignIn.Commands;

namespace ST.Application.Features.IAM.ExternalSignIn.Validators;

public sealed class RevokeSignInBindingRequestCommandValidator : AbstractValidator<RevokeSignInBindingRequestCommand>
{
    public RevokeSignInBindingRequestCommandValidator()
    {
        RuleFor(command => command.RequestId).NotEmpty();
    }
}
