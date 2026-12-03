using FluentValidation;
using ST.Application.Features.IAM.ExternalSignIn.Commands;

namespace ST.Application.Features.IAM.ExternalSignIn.Validators;

public sealed class RemoveSignInBindingCommandValidator : AbstractValidator<RemoveSignInBindingCommand>
{
    public RemoveSignInBindingCommandValidator()
    {
        RuleFor(command => command.BindingId).NotEmpty();
    }
}
