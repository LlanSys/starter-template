using FluentValidation;
using ST.Application.Features.IAM.ExternalSignIn.Commands;

namespace ST.Application.Features.IAM.ExternalSignIn.Validators;

public sealed class ConfigureSignInAccountCreationCommandValidator : AbstractValidator<ConfigureSignInAccountCreationCommand>
{
    public ConfigureSignInAccountCreationCommandValidator()
    {
        RuleFor(command => command.BindingId).NotEmpty();
        RuleFor(command => command.RoleId).NotEmpty().MaximumLength(450).When(command => command.AutoJoin)
            .WithMessage("Choose the role for accounts created on first sign-in.");
    }
}
