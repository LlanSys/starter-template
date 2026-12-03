using FluentValidation;
using ST.Application.Features.IAM.ExternalSignIn.Commands;

namespace ST.Application.Features.IAM.ExternalSignIn.Validators;

public sealed class ReleaseSignInBindingCommandValidator : AbstractValidator<ReleaseSignInBindingCommand>
{
    public ReleaseSignInBindingCommandValidator()
    {
        RuleFor(command => command.TenantId).NotEmpty();
        RuleFor(command => command.BindingId).NotEmpty();
        RuleFor(command => command.Reason).NotEmpty().MinimumLength(10).MaximumLength(500)
            .WithMessage("Give a reason between 10 and 500 characters.");
    }
}
